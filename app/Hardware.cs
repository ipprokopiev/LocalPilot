using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

partial class Pilot {
    const long MiB=1024L*1024, GiB=1024*MiB;
    sealed record GpuInfo(string Id,string Name,long Total,long? Used=null,long? Shared=null,int? Busy=null){
        public long Free=>Total>=GiB&&Used.HasValue?Math.Max(0,Total-Used.Value):0;
    }
    sealed record LoadInfo(int? Cpu,long Total,long Free,GpuInfo[] Devices){
        public static readonly LoadInfo Unknown=new(null,0,0,[]);
        public GpuInfo? Primary=>Devices.OrderByDescending(g=>g.Total).ThenByDescending(g=>g.Busy).FirstOrDefault();
        public bool Tight=>Total>0&&Free<Math.Max(2*GiB,Total/8);
        public long Budget=>Math.Max(0,Free-Math.Max(1536*MiB,Total/10))+
            Math.Max(0,(Primary?.Free??0)-512*MiB);
    }
    sealed partial class Diagnostics {
        internal static (long total,long free) Physical(){
            var m=new Memory{Length=(uint)Marshal.SizeOf<Memory>()};
            return GlobalMemoryStatusEx(ref m)?((long)m.Total,(long)m.Available):(0,0);
        }
        internal static void ResourceChoice(LoadInfo load,bool changed,int threads){
            Event($"resources cpu={load.Cpu} freeMiB={load.Free/MiB} gpu={load.Primary?.Busy} vramFreeMiB={load.Primary?.Free/MiB} changed={changed} threads={threads}");
        }
    }

    sealed class Hardware:IDisposable {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
        long prevIdle,prevTime;
        int? Cpu(){
            if(!GetSystemTimes(out long idle,out long kernel,out long user))return null;
            long time=kernel+user,delta=time-prevTime;
            int? value=prevTime>0&&delta>0?Math.Clamp((int)Math.Round(100d*(delta-(idle-prevIdle))/delta),0,100):null;
            prevTime=time;prevIdle=idle;
            return value;
        }

        [ComImport,Guid("770aae78-f26f-4dba-a829-253c83d1b387"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Factory {
            void SetPrivateData();void SetPrivateDataInterface();void GetPrivateData();void GetParent();
            void EnumAdapters();void MakeWindowAssociation();void GetWindowAssociation();void CreateSwapChain();void CreateSoftwareAdapter();
            [PreserveSig] int EnumAdapters1(uint index,out Adapter adapter);
        }
        [ComImport,Guid("29038f61-3839-4626-91fd-086879011a05"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Adapter {
            void SetPrivateData();void SetPrivateDataInterface();void GetPrivateData();void GetParent();
            void EnumOutputs();void GetDesc();void CheckInterfaceSupport();
            void GetDesc1(out Description desc);
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Description {
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
            public uint Vendor,Device,SubSys,Revision;
            public nuint Dedicated,System,Shared;
            public uint Low,High,Flags;
        }
        [DllImport("dxgi.dll",PreserveSig=false)]static extern void CreateDXGIFactory1(ref Guid guid,out Factory factory);
        static GpuInfo[] Adapters(){
            var result=new List<GpuInfo>();
            var id=typeof(Factory).GUID;
            CreateDXGIFactory1(ref id,out var factory);
            try{
                for(uint i=0;i<32&&factory.EnumAdapters1(i,out var adapter)==0;i++){
                    try{
                        adapter.GetDesc1(out var desc);
                        if((desc.Flags&2)==0)result.Add(new($"luid_0x{desc.High:x8}_0x{desc.Low:x8}",desc.Name,(long)desc.Dedicated));
                    }finally{Marshal.ReleaseComObject(adapter);}
                }
            }finally{Marshal.ReleaseComObject(factory);}
            return result.ToArray();
        }

        [DllImport("pdh.dll")]static extern uint PdhOpenQueryW(nint data,nint context,out nint query);
        [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern uint PdhAddEnglishCounterW(nint query,string path,nint ctx,out nint counter);
        [DllImport("pdh.dll")]static extern uint PdhCollectQueryData(nint query);
        [DllImport("pdh.dll")]static extern uint PdhGetFormattedCounterArrayW(nint counter,uint fmt,ref uint bytes,out uint count,nint data);
        [DllImport("pdh.dll")]static extern uint PdhCloseQuery(nint query);
        [StructLayout(LayoutKind.Sequential)]struct Reading {public nint Name;public uint Status;public double Value;}
        nint query,engines,dedicated,shared;
        GpuInfo[]? devices;
        long refresh;
        static Dictionary<string,double> Values(nint counter){
            var rows=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
            uint bytes=0;
            if(counter==0)return rows;
            PdhGetFormattedCounterArrayW(counter,0x200,ref bytes,out _,0);
            if(bytes is 0 or >8388608)return rows;
            int stride=Marshal.SizeOf<Reading>();
            nint block=Marshal.AllocHGlobal((int)bytes);
            try{
                if(PdhGetFormattedCounterArrayW(counter,0x200,ref bytes,out uint count,block)!=0||count>bytes/stride)return rows;
                for(int i=0;i<count;i++){
                    var row=Marshal.PtrToStructure<Reading>(block+i*stride);
                    if(row.Status>1||row.Name==0||!double.IsFinite(row.Value)||row.Value<0)continue;
                    var name=Marshal.PtrToStringUni(row.Name)!;
                    int at=name.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);
                    if(at<0)continue;
                    string key=name[at..];
                    rows[key]=rows.GetValueOrDefault(key)+row.Value;
                }
            }finally{Marshal.FreeHGlobal(block);}
            return rows;
        }
        static double? For(Dictionary<string,double> values,string id,bool busy=false){
            var matches=values.Where(x=>x.Key.StartsWith(id+"_",StringComparison.OrdinalIgnoreCase)).Select(x=>(double?)x.Value);
            return busy?matches.Max():matches.FirstOrDefault();
        }
        bool disposed;
        public LoadInfo Sample(){
            lock(this){
                if(disposed)return LoadInfo.Unknown;
                var cpu=Cpu();var mem=Diagnostics.Physical();
                try{
                    if(devices==null||Environment.TickCount64>=refresh){
                        refresh=Environment.TickCount64+300000;
                        devices=Adapters();
                        if(query!=0)PdhCloseQuery(query);
                        query=engines=dedicated=shared=0;
                        if(PdhOpenQueryW(0,0,out query)==0){
                            PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",0,out engines);
                            PdhAddEnglishCounterW(query,@"\GPU Adapter Memory(*)\Dedicated Usage",0,out dedicated);
                            PdhAddEnglishCounterW(query,@"\GPU Adapter Memory(*)\Shared Usage",0,out shared);
                        }
                    }
                    if(query!=0&&PdhCollectQueryData(query)==0){
                        var e=Values(engines);var d=Values(dedicated);var s=Values(shared);
                        return new(cpu,mem.total,mem.free,devices.Select(g=>g with{
                            Used=(long?)For(d,g.Id),Shared=(long?)For(s,g.Id),
                            Busy=For(e,g.Id,true) is double v?(int)Math.Clamp(Math.Round(v),0,100):null
                        }).ToArray());
                    }
                }catch(Exception ex){if(devices==null)devices=[];Diagnostics.Error("resources.sample",ex);}
                return new(cpu,mem.total,mem.free,devices??[]);
            }
        }
        public void Dispose(){lock(this){disposed=true;if(query!=0)PdhCloseQuery(query);query=0;}}
    }
}
