using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class DeviceSettings : Form {
    readonly Color field=Color.FromArgb(43,47,54);
    readonly Color accent=Color.FromArgb(138,221,200);
    readonly Color muted=Color.FromArgb(179,188,198);
    readonly TextBox alias=new TextBox{MaxLength=32,BorderStyle=BorderStyle.FixedSingle};
    readonly ComboBox mode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat};
    readonly NumericUpDown seconds=new NumericUpDown{Minimum=Preferences.Min,Maximum=Preferences.Max,BorderStyle=BorderStyle.FixedSingle};
    readonly Label summary=new Label{TextAlign=ContentAlignment.MiddleLeft};
    readonly Font ui=new Font("Microsoft YaHei UI",10);
    void Place(Control c,int x,int y,int w,int h){
        c.SetBounds(x,y,w,h);
        Controls.Add(c);
    }
    void Caption(string text,int y){
        Place(new Label{Text=text,ForeColor=muted,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true},20,y,340,24);
    }
    Button ActionButton(string text,int x,int w,bool primary=false){
        var b=new Button{Text=text,FlatStyle=FlatStyle.Flat,BackColor=primary?accent:field,
            ForeColor=primary?BackColor:ForeColor,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;
        Place(b,x,260,w,35);
        return b;
    }
    void UpdateSummary(){
        seconds.Enabled=mode.SelectedIndex==1;
        int n=(int)seconds.Value;
        summary.Text=mode.SelectedIndex==0?"沿用设备协议的默认设置":mode.SelectedIndex==2?"只在面板点「刷新」时查询":
            n<60?"每 "+n+" 秒查询一次":n%3600==0?"每 "+n/3600+" 小时查询一次":"每 "+n/60+" 分钟"+(n%60==0?"":" "+n%60+" 秒")+"查询一次";
        summary.ForeColor=seconds.Enabled&&n<30?Color.FromArgb(255,180,116):muted;
    }
    internal DeviceSettings(BatteryReader.Device device,Preferences settings){
        Text="设备设置 · "+device.Label;
        Font=ui;
        AutoScaleMode=AutoScaleMode.Dpi;
        AutoScaleDimensions=new SizeF(96,96);
        ClientSize=new Size(380,315);
        BackColor=Color.FromArgb(26,29,34);
        ForeColor=Color.WhiteSmoke;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;ShowIcon=false;MaximizeBox=false;MinimizeBox=false;TopMost=true;
        var pref=settings.Get(device.Id);
        Caption("设备名　·　留空恢复自动识别",14);
        alias.BackColor=field;alias.ForeColor=ForeColor;alias.Text=pref.Alias;
        Place(alias,20,43,340,28);
        Caption("原名　"+device.Model.Replace("&","&&"),74);
        Caption("电量刷新间隔",111);
        mode.Items.AddRange(new object[]{device.DefaultSeconds==0?"默认 · 仅手动":"默认 · 5 分钟","自定义","仅手动"});
        mode.BackColor=field;mode.ForeColor=ForeColor;
        Place(mode,20,141,182,30);
        seconds.BackColor=field;seconds.ForeColor=ForeColor;
        seconds.Value=pref.Seconds>0?pref.Seconds:300;
        Place(seconds,215,142,110,30);
        Place(new Label{Text="秒",TextAlign=ContentAlignment.MiddleCenter},327,142,34,26);
        Place(summary,20,176,340,26);
        Caption("5 秒至 24 小时，频繁查询可能影响设备休眠。",205);
        mode.SelectedIndexChanged+=(s,e)=>UpdateSummary();
        seconds.ValueChanged+=(s,e)=>UpdateSummary();
        mode.SelectedIndex=pref.Seconds<0?0:pref.Seconds==0?2:1;
        ActionButton("恢复默认",20,100).Click+=(s,e)=>{alias.Clear();mode.SelectedIndex=0;seconds.Value=300;};
        var cancel=ActionButton("取消",192,78);
        cancel.DialogResult=DialogResult.Cancel;CancelButton=cancel;
        var save=ActionButton("保存",280,80,true);
        AcceptButton=save;
        save.Click+=(s,e)=>{
            try{
                int n=mode.SelectedIndex==0?-1:0;
                if(mode.SelectedIndex==1&&(!int.TryParse(seconds.Text,out n)||n<Preferences.Min||n>Preferences.Max))
                    throw new ArgumentException("请输入 5 至 86400 之间的整数秒数。");
                settings.Save(device.Id,new Preferences.Entry(alias.Text,n));
                DialogResult=DialogResult.OK;
            }catch(Exception error){MessageBox.Show(this,error.Message,"未能保存",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        };
        Shown+=(s,e)=>{alias.Focus();alias.SelectAll();};
    }
    protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)ui.Dispose();}
}
