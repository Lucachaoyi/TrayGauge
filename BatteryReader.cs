using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
using System.Linq;
using System.Threading;
using Windows.Gaming.Input;
using Windows.System.Power;

internal static partial class BatteryReader {
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int n, ref Guid g, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid g, string id, [Out] char[] list, int n, int flags);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("hid.dll")] [return:MarshalAs(UnmanagedType.U1)] static extern bool HidD_FlushQueue(SafeFileHandle h);
    [DllImport("kernel32.dll", SetLastError=true)] static extern bool ReadFile(SafeFileHandle h, IntPtr b, uint size, IntPtr n, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError=true)] static extern bool WriteFile(SafeFileHandle h, IntPtr b, uint size, IntPtr n, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError=true)] static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr ov, out uint n, bool wait);
    [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, IntPtr ov);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern IntPtr CreateEvent(IntPtr attr, bool manual, bool state, string name);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    internal sealed class Reading {
        public int? Level;
        public string Reported;
        public bool Charging;
        public int? BatteryBand;
        public string Status;
    }

    static string[] Paths() {
        var g=new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");
        for(int i=0;i<3;i++){
            int n;
            int status=CM_Get_Device_Interface_List_SizeW(out n,ref g,null,0);
            if(status!=0) throw new InvalidOperationException("无法枚举设备 ("+status+")");
            char[] list=new char[n];
            status=CM_Get_Device_Interface_ListW(ref g,null,list,n,0);
            if(status==0) return new string(list).Split(new[]{'\0'}, StringSplitOptions.RemoveEmptyEntries);
            if(status!=0x1a) throw new InvalidOperationException("无法枚举设备 ("+status+")");
        }
        throw new InvalidOperationException("设备列表正在变化");
    }

    // The report buffer is pinned until the overlapped request completes, including cancellation.
    static int Transfer(SafeFileHandle h, byte[] data, bool sending, uint timeout) {
        IntPtr ev=CreateEvent(IntPtr.Zero,true,false,null);
        if(ev==IntPtr.Zero) throw new Win32Exception();
        int size=IntPtr.Size*3+8;
        IntPtr ov=Marshal.AllocHGlobal(size);
        var pin=GCHandle.Alloc(data,GCHandleType.Pinned);
        try{
            Marshal.Copy(new byte[size],0,ov,size);
            Marshal.WriteIntPtr(ov,IntPtr.Size*2+8,ev);
            IntPtr ptr=pin.AddrOfPinnedObject();
            bool ok=sending?WriteFile(h,ptr,(uint)data.Length,IntPtr.Zero,ov):ReadFile(h,ptr,(uint)data.Length,IntPtr.Zero,ov);
            if(!ok){
                int error=Marshal.GetLastWin32Error();
                if(error!=997) throw new Win32Exception(error);
                if(WaitForSingleObject(ev,timeout)!=0){
                    CancelIoEx(h,ov);
                    uint ignored; GetOverlappedResult(h,ov,out ignored,true);
                    return 0;
                }
            }
            uint count;
            if(!GetOverlappedResult(h,ov,out count,false)) throw new Win32Exception();
            return (int)count;
        } finally { pin.Free(); Marshal.FreeHGlobal(ov); CloseHandle(ev); }
    }

    static byte[] Exchange(SafeFileHandle h,int size,byte[] cmd,Func<byte[],int,bool> match,int inputSize=0) {
        var output=new byte[size];
        Array.Copy(cmd,output,cmd.Length);
        HidD_FlushQueue(h);
        if(Transfer(h,output,true,650)==0) return null;
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<850){
            var input=new byte[inputSize==0?size:inputSize];
            int n=Transfer(h,input,false,(uint)Math.Max(1,850-clock.ElapsedMilliseconds));
            if(n==0) return null;
            if(match(input,n)) return input;
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct XInputBattery {
        public byte Type;
        public byte Band;
    }

    [DllImport("xinput1_4.dll")]
    static extern uint XInputGetBatteryInformation(uint index, byte deviceType, out XInputBattery battery);

    static bool controllerApiStarted;

    static Reading ReadControllerCapacity(int vid,int pid,out string name) {
        name=null;
        Func<RawGameController,bool> matchesId=c=>c.HardwareVendorId==vid && c.HardwareProductId==pid;
        try {
            var controllers = RawGameController.RawGameControllers;
            if (!controllerApiStarted) {
                controllerApiStarted = true;
                // WinRT discovers controllers asynchronously after first access.
                for (int i = 0; i < 8 && !controllers.Any(matchesId); i++) {
                    Thread.Sleep(200);
                    controllers = RawGameController.RawGameControllers;
                }
            }
            var matches = controllers.Where(matchesId).Take(2).ToArray();
            if (matches.Length != 1) return null;

            try{name=matches[0].DisplayName;}catch(Exception){}
            var report = matches[0].TryGetBatteryReport();
            if (report == null || report.Status == BatteryStatus.NotPresent) return null;

            var remaining = report.RemainingCapacityInMilliwattHours;
            var full = report.FullChargeCapacityInMilliwattHours;
            if (!remaining.HasValue || remaining.Value < 0 || !full.HasValue || full.Value <= 0)
                return null;

            return new Reading {
                Level = Math.Min(100, (int)Math.Round(100.0 * remaining.Value / full.Value)),
                Charging = report.Status == BatteryStatus.Charging
            };
        } catch (COMException) {
            return null;
        } catch (UnauthorizedAccessException) {
            return null;
        }
    }

    static Reading ReadBands() {
        // XInput does not expose a hardware ID for each slot. Only use its
        // battery reading when there is exactly one wireless gamepad.
        int? band = null;
        for (uint i = 0; i < 4; i++) {
            XInputBattery battery;
            if (XInputGetBatteryInformation(i, 0, out battery) != 0 || battery.Type <= 1)
                continue;
            if (band.HasValue || battery.Band > 3 || battery.Type == 255)
                return new Reading { Status = "无法确认手柄电量" };
            band = battery.Band;
        }

        return band.HasValue
            ? new Reading { BatteryBand = band }
            : new Reading { Status = "设备暂未报告电量" };
    }

}
