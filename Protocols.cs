using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32.SafeHandles;

internal static partial class BatteryReader {
    [DllImport("hid.dll")]static extern bool HidD_GetPreparsedData(SafeFileHandle h,out IntPtr p);
    [DllImport("hid.dll")]static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")]static extern int HidP_GetCaps(IntPtr p,[Out] ushort[] caps);
    [DllImport("hid.dll")]static extern bool HidD_SetFeature(SafeFileHandle h,byte[] b,int size);
    [DllImport("hid.dll")]static extern bool HidD_GetFeature(SafeFileHandle h,[In,Out]byte[] b,int size);
    internal sealed class Device {
        internal string Model,Brand,Label,Icon,Key;
        internal Reading Value;
        internal bool Keep;
        internal string Id,Alias;
        internal int Seconds,DefaultSeconds;
        internal string Title=>string.IsNullOrEmpty(Alias)?Model:Alias;
    }
    internal sealed class Batch {
        internal List<Device> Rows=new List<Device>();
        internal int Errors,Loaded;
    }
    static string A(XElement x,string key,string fallback=null){
        return (string)x.Attribute(key)??fallback??throw new FormatException(key);
    }
    static int I(XElement x,string key,int fallback=-1){
        return (int?)x.Attribute(key)??fallback;
    }
    static int Hex(string s){return Convert.ToUInt16(s,16);}
    static bool Within(int value,string range){
        var parts=range.Split('-');
        return value>=int.Parse(parts.First())&&value<=int.Parse(parts.Last());
    }
    static string[] Tokens(string s){return s.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);}
    static byte Resolve(string s,byte slot,byte? capture){
        if(s=="$slot")return slot;
        if(s=="$value")return capture??throw new FormatException("capture");
        return Convert.ToByte(s,16);
    }
    internal delegate byte[] Query(byte[] request,Func<byte[],int,bool> accept);
    internal static Reading Run(XElement hid,int size,byte slot,Query query){
        byte? capture=null;
        var result=new Reading();
        foreach(var step in hid.Elements("step")){
            var cmd=new byte[size];
            var data=Tokens(A(step,"send")).Select(x=>Resolve(x,slot,capture)).ToArray();
            if(data.Length==0||data.Length>size)throw new FormatException("send");
            data.CopyTo(cmd,0);
            string check=A(step,"checksum","none");
            if(check!="none"){
                int end=Math.Min(size-1,I(step,"end",size-1)),start=I(step,"start",0);
                if(end<data.Length||start<0||start>=end||(check!="sum"&&check!="xor"))throw new FormatException("checksum");
                for(int j=start;j<end;j++)cmd[end]=unchecked((byte)(check=="sum"?cmd[end]+cmd[j]:cmd[end]^cmd[j]));
            }
            var prefix=Tokens(A(step,"expect")).Select(x=>x=="??" ? (byte?)null:Resolve(x,slot,capture)).ToArray();
            int level=I(step,"level"),charge=I(step,"charging"),save=I(step,"capture"),scale=I(step,"max",100),shift=I(step,"shift",0);
            int min=new[]{prefix.Length,I(step,"min"),level+1,charge+1,save+1}.Max();
            if(prefix.Length==0||scale<1||scale>255||shift<0||shift>7||min>1024)throw new FormatException("step");
            var valid=A(step,"valid","").Split(',').Where(x=>x!="").Select(byte.Parse).ToArray();
            var on=A(step,"on","1").Split(',').Select(byte.Parse).ToArray();
            byte[] reply=query(cmd,(b,n)=>{
                if(n<min||n>b.Length)return false;
                for(int j=0;j<prefix.Length;j++)if(prefix[j].HasValue&&prefix[j]!=b[j])return false;
                return (level<0||b[level]<=scale)&&(save<0||b[save]!=0)&&
                    (charge<0||valid.Length==0||valid.Contains(b[charge]));
            });
            if(reply==null){
                if((bool?)step.Attribute("optional")==true)continue;
                return null;
            }
            if(save>=0)capture=reply[save];
            if(level>=0)result.Level=(reply[level]*100+scale/2)/scale;
            if(charge>=0)result.Charging=on.Contains((byte)(reply[charge]>>shift));
        }
        return result.Level.HasValue?result:null;
    }

    // Only the transport touches native handles. The XML supplies the query sequence.
    static Reading Hid(XElement hid,XElement match,string path){
        using(var h=CreateFileW(path,0xc0000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero)){
            if(h.IsInvalid)throw new Win32Exception();
            bool feature=A(hid,"mode","interrupt")=="feature";
            int size=A(hid,"size")=="auto"?0:I(hid,"size"),input=size;
            if(feature||size==0||hid.Attribute("page")!=null){
                IntPtr p;
                if(!HidD_GetPreparsedData(h,out p))return null;
                var caps=new ushort[32];
                try{if(HidP_GetCaps(p,caps)!=0x110000)return null;}
                finally{HidD_FreePreparsedData(p);}
                if(hid.Attribute("page")!=null&&caps[1]!=Hex(A(hid,"page")))return null;
                if(hid.Attribute("usage")!=null&&caps[0]!=Hex(A(hid,"usage")))return null;
                if(feature){if(caps[4]!=size)return null;}
                else{
                    if(!Within(caps[2],A(hid,"input"))||!Within(caps[3],A(hid,"output")))return null;
                    size=caps[3];input=caps[2];
                }
            }
            if(size<1||size>1024||input<1||input>1024)throw new FormatException("size");
            byte slot=Convert.ToByte(A(match,"slot","00"),16);
            var reading=Run(hid,size,slot,(cmd,accept)=>{
                if(!feature)return Exchange(h,size,cmd,accept,input);
                if(!HidD_SetFeature(h,cmd,size))return null;
                Thread.Sleep(Math.Min(250,Math.Max(0,I(hid,"delay",0))));
                var reply=new byte[size];reply[0]=cmd[0];
                return HidD_GetFeature(h,reply,size)&&accept(reply,size)?reply:null;
            });
            if(reading!=null&&A(hid,"identity","")=="hidpp-name"){
                try{reading.Reported=RemoteName(slot,(cmd,accept)=>Exchange(h,size,cmd,accept,input));}
                catch(Exception){ }
            }
            return reading;
        }
    }
    static Reading Transport(XElement rule,XElement match,string path){
        if(rule.Name=="hid")return Hid(rule,match,path);
        string name=null;
        foreach(string source in A(rule,"sources").Split(',')){
            Reading r;
            switch(source){
                case "capacity":r=ReadControllerCapacity(Hex(A(match,"vid")),Hex(A(match,"pid")),out name);break;
                case "xinput":r=ReadBands();break;
                default:throw new FormatException("source");
            }
            if(r!=null){r.Reported=name;return r;}
        }
        return null;
    }
    internal static Batch Read(bool manual,PollPlan plan){
        try{return Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"protocols"),Paths(),manual,Transport,plan);}
        catch(Exception){return new Batch{Errors=1};}
    }
    internal static Batch Load(string folder,string[] paths,bool manual,Func<XElement,XElement,string,Reading> transport,PollPlan plan=null){
        var batch=new Batch();
        if(!Directory.Exists(folder))return batch;
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in Directory.GetFiles(folder,"*.xml").OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
            try{
                XElement root;
                using(var reader=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536}))
                    root=XElement.Load(reader);
                if(root.Name!="device"||!root.Elements("match").Any())throw new FormatException();
                var rule=root.Elements().Single(x=>x.Name=="windows"||x.Name=="hid");
                if(rule.Name=="hid"){
                    if(!rule.Elements("step").Any(x=>x.Attribute("level")!=null)||rule.Elements("step").Count()>8)throw new FormatException();
                    int testSize=A(rule,"size")=="auto"?64:I(rule,"size");
                    if(testSize<1||testSize>1024)throw new FormatException();
                    Run(rule,testSize,1,(cmd,accept)=>Enumerable.Repeat((byte)1,1024).ToArray());
                }
                var row=new Device{Label=A(root,"label"),Icon=A(root,"icon",""),Key=root.ToString()};
                row.DefaultSeconds=(bool?)root.Attribute("manual")==true?0:300;
                row.Id=A(root,"id",string.Join("|",root.Elements("match").Select(m=>
                    (A(m,"vid")+":"+A(m,"pid")+":"+A(m,"interface","")).ToUpperInvariant()).OrderBy(x=>x,StringComparer.Ordinal)));
                var pref=plan?.Settings.Get(row.Id);
                row.Alias=pref?.Alias??"";
                row.Seconds=pref!=null&&pref.Seconds>=0?pref.Seconds:row.DefaultSeconds;
                var candidates=new List<Tuple<XElement,string>>();
                foreach(var m in root.Elements("match")){
                    string key="VID_"+Hex(A(m,"vid")).ToString("X4")+"&PID_"+Hex(A(m,"pid")).ToString("X4")+"&"+A(m,"interface","");
                    foreach(var path in paths.Where(x=>x.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0&&!used.Contains(x)))
                        candidates.Add(Tuple.Create(m,path));
                }
                batch.Loaded++;
                if(candidates.Count==0)continue;
                var selected=candidates[0];
                bool wait=!manual&&(plan==null?row.Seconds==0:!plan.Due(row.Key,row.Seconds));
                if(!wait)plan?.Started(row.Key);
                string error="设备暂未响应";
                if(wait){row.Keep=true;error="点击刷新读取";}
                else foreach(var c in candidates){
                    try{row.Value=transport(rule,c.Item1,c.Item2);if(row.Value!=null){selected=c;break;}}
                    catch(Win32Exception ex){if(ex.NativeErrorCode==5)error="无法访问设备";}
                }
                foreach(var c in candidates)used.Add(c.Item2);
                if(row.Value==null)row.Value=new Reading{Status=error};
                if(wait&&plan!=null&&plan.WasPresent(row.Key)){row.Model=row.Label;row.Brand="";}
                else Identify(row,selected.Item2,A(selected.Item1,"vid")+":"+A(selected.Item1,"pid"));
                batch.Rows.Add(row);
            }catch(Exception){batch.Errors++;}
        }
        return batch;
    }
}
