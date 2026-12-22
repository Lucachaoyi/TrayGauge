using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using B=BatteryReader;
static class ProtocolTests {
    static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);}
    static void Main(string[] args){
        var folder=args[0];
        foreach(var file in Directory.GetFiles(folder,"*.xml")){
            var root=XElement.Load(file);
        }
        var paths=new[]{"VID_258A&PID_024F&","VID_1532&PID_007B&","VID_1038&PID_12E0&MI_04#"};
        Func<XElement,XElement,string,B.Reading> simulate=(rule,match,path)=>{
            return B.Run(rule,rule.Attribute("size").Value=="auto"?20:(int)rule.Attribute("size"),1,(cmd,accept)=>{
                Check(!accept(new byte[1],1),"short");
                var r=new byte[cmd.Length];
                switch(match.Attribute("pid").Value){
                    case "024F":
                        Check(cmd[19]==94,"sum");r[0]=19;r[1]=74;r[5]=42;r[6]=16;break;
                    case "007B":
                        Check(cmd[89]==(2^7^cmd[8]),"xor");
                        Array.Copy(cmd,r,9);r[1]=2;r[10]=(byte)(cmd[8]==128?128:1);break;
                    case "12E0":
                        Check(cmd[0]==6&&cmd[1]==176,"poll");r[0]=6;r[1]=176;r[6]=6;r[15]=1;
                        Check(!accept(r,r.Length),"offline");r[15]=2;break;
                }
                Check(accept(r,r.Length),"response");return r;
            });
        };
        var batch=B.Load(folder,paths,true,simulate);
        Check(batch.Errors==0 && batch.Rows.Count==3,"profiles");
        Check(batch.Rows.Select(x=>x.Value.Level.Value).OrderBy(x=>x).SequenceEqual(new[]{42,50,75}),"levels");
        Console.WriteLine("Three simulated profiles passed");
    }
}
