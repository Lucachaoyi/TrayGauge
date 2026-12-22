using System;
using System.Text;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static partial class BatteryReader {
    [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle h, [Out] byte[] text,int size);
    [DllImport("hid.dll")] static extern bool HidD_GetManufacturerString(SafeFileHandle h,[Out] byte[] text,int size);
    [StructLayout(LayoutKind.Sequential)] struct PropertyKey {public Guid format; public uint id;}
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint dev,string id,uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent,uint dev,uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_PropertyW(uint dev,ref PropertyKey key,out uint type,[Out] byte[] data,ref uint length,uint flags);

    static string Clean(string value){
        if(string.IsNullOrWhiteSpace(value))return "";
        return new string(value.Split('\0')[0].Where(c=>!char.IsControl(c)).Take(120).ToArray()).Trim();
    }
    static string BusName(string path){
        if(!path.StartsWith(@"\\?\",StringComparison.OrdinalIgnoreCase))return "";
        string id=string.Join(@"\",path.Substring(4).Split('#').Take(3));
        uint dev;
        if(CM_Locate_DevNodeW(out dev,id,0)!=0)return "";
        var key=new PropertyKey{format=new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"),id=4};
        for(int i=0;i<3;i++){
            byte[] data=new byte[1024]; uint type,n=(uint)data.Length;
            if(CM_Get_DevNode_PropertyW(dev,ref key,out type,data,ref n,0)==0&&type==18){
                string name=Clean(Encoding.Unicode.GetString(data));
                if(name.Length>0)return name;
            }
            uint parent;
            if(CM_Get_Parent(out parent,dev,0)!=0)break;
            dev=parent;
        }
        return "";
    }
    internal static string[] Descriptors(string path){
        var data=new byte[512];
        string product="",manufacturer="";
        using(var h=CreateFileW(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero)){
            if(!h.IsInvalid){
                if(HidD_GetProductString(h,data,data.Length))product=Clean(Encoding.Unicode.GetString(data));
                Array.Clear(data,0,data.Length);
                if(HidD_GetManufacturerString(h,data,data.Length))manufacturer=Clean(Encoding.Unicode.GetString(data));
            }
        }
        return new[]{product,manufacturer,BusName(path)};
    }
    // HID++ 2.0 feature 0005, GetDeviceNameType. Fetch length, then UTF-8 chunks.
    internal static string RemoteName(byte slot, Query query){
        Func<byte,byte,byte,byte,byte[]> ask=(index,fn,a,b)=>query(new byte[]{17,slot,index,fn,a,b},
            (r,n)=>n>=5&&r[0]==17&&r[1]==slot&&r[2]==index&&r[3]==fn);
        var info=ask(0,14,0,5);
        if(info==null||info[4]==0)return "";
        byte feature=info[4];
        var count=ask(feature,14,0,0);
        if(count==null||count[4]==0||count[4]>96)return "";
        var bytes=new byte[count[4]];
        for(int start=0;start<bytes.Length;start+=16){
            var part=ask(feature,30,(byte)start,0);
            int length=Math.Min(16,bytes.Length-start);
            if(part==null||part.Length<4+length)return "";
            Array.Copy(part,4,bytes,start,length);
        }
        return Clean(new UTF8Encoding(false,true).GetString(bytes));
    }
    internal static void Identify(Device row,string path,string ids){
        row.Model=row.Label;row.Brand=ids;
        try{
            var fields=Descriptors(path);
            var raw=Clean(row.Value.Reported);
            var product=fields[0];
            var bus=fields[2];
            if(raw!="")row.Model=raw;
            else if(product!="" && product.Length>=bus.Length)row.Model=product;
            else if(bus!="")row.Model=bus;
            if(fields[1]!=""&&!row.Model.StartsWith(fields[1],StringComparison.OrdinalIgnoreCase))
                row.Brand=fields[1]+" · "+ids;
        }catch(Exception){ /* Identity must never discard a battery reading. */ }
    }
}
