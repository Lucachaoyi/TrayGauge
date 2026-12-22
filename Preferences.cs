using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

internal sealed class Preferences {
    internal const int Min=5, Max=86400;
    internal sealed class Entry {
        internal readonly string Alias;
        internal readonly int Seconds; // -1 follows protocol, 0 disables automatic reads
        internal Entry(string alias,int seconds){
            Alias=(alias??"").Trim();
            if(Alias.Length>32||Alias.Any(char.IsControl)||seconds < -1||seconds>Max||(seconds>0&&seconds<Min))
                throw new ArgumentException("名称最多 32 个字符，自动刷新间隔为 5 秒至 24 小时。");
            XmlConvert.VerifyXmlChars(Alias);
            Seconds=seconds;
        }
    }
    readonly string file;
    Dictionary<string,Entry> items=new Dictionary<string,Entry>();
    internal bool Invalid{get;private set;}
    internal Preferences(string path){
        file=path;
        if(!File.Exists(file))return;
        try{
            using(var reader=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1048576})){
                var root=XElement.Load(reader);
                if(root.Name!="preferences")throw new FormatException();
                foreach(var x in root.Elements("device"))
                    items.Add((string)x.Attribute("id"),new Entry((string)x.Attribute("alias"),(int)x.Attribute("seconds")));
            }
        }catch(Exception){Invalid=true;items.Clear();}
    }
    internal Entry Get(string id){
        Entry e;
        return items.TryGetValue(id,out e)?e:new Entry("",-1);
    }
    internal void Save(string id,Entry entry){
        var next=new Dictionary<string,Entry>(items);
        if(entry.Alias.Length==0&&entry.Seconds==-1)next.Remove(id);else next[id]=entry;
        var xml=new XElement("preferences",next.OrderBy(p=>p.Key).Select(p=>new XElement("device",
            new XAttribute("id",p.Key),new XAttribute("alias",p.Value.Alias),new XAttribute("seconds",p.Value.Seconds))));
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            xml.Save(temp);
            if(File.Exists(file))File.Replace(temp,file,Invalid?file+"."+Guid.NewGuid().ToString("N")+".bak":null);
            else File.Move(temp,file);
            items=next;
            Invalid=false;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
internal sealed class PollPlan {
    readonly Func<long> now;
    readonly HashSet<string> present=new HashSet<string>();
    internal bool WasPresent(string key){return present.Contains(key);}
    readonly Dictionary<string,long> last=new Dictionary<string,long>();
    internal readonly Preferences Settings;
    internal PollPlan(Preferences settings,Func<long> clock=null){
        Settings=settings;
        var watch=Stopwatch.StartNew();
        now=clock??(()=>watch.ElapsedMilliseconds);
    }
    internal bool Due(string key,int seconds){
        long at;
        return seconds>0&&(!last.TryGetValue(key,out at)||now()-at>=seconds*1000L);
    }
    internal void Started(string key){last[key]=now();}
    internal int Delay(IEnumerable<BatteryReader.Device> rows){
        long remaining=300000;
        var active=new HashSet<string>();
        foreach(var row in rows){
            active.Add(row.Key);
            long at;
            if(row.Seconds>0&&last.TryGetValue(row.Key,out at))
                remaining=Math.Min(remaining,at+row.Seconds*1000L-now());
        }
        present.Clear();
        present.UnionWith(active);
        foreach(var key in last.Keys.Where(x=>!active.Contains(x)).ToArray())last.Remove(key);
        return (int)Math.Max(250,remaining);
    }
}
