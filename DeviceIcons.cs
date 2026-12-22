using System.Drawing;
using System.Drawing.Drawing2D;

internal static class DeviceIcons {
    internal static string Kind(string icon,string label){
        if(!string.IsNullOrEmpty(icon))return icon;
        switch(label){
            case "鼠标":return "mouse";
            case "键盘":return "keyboard";
            case "手柄":return "controller";
            case "耳机":case "头戴耳机":return "headphones";
            case "入耳耳机":case "耳塞":return "earbuds";
            case "音箱":case "音响":return "speaker";
            case "触控板":return "trackpad";
            case "麦克风":return "microphone";
            default:return "device";
        }
    }
    internal static Color Accent(string kind){
        switch(kind){
            case "mouse":return Color.FromArgb(243,225,74);
            case "keyboard":return Color.FromArgb(138,221,200);
            case "controller":return Color.FromArgb(164,226,139);
            case "headphones":case "earbuds":return Color.FromArgb(150,194,255);
            case "speaker":return Color.FromArgb(199,175,255);
            case "microphone":return Color.FromArgb(255,169,188);
            case "trackpad":return Color.FromArgb(144,215,243);
            default:return Color.FromArgb(203,209,220);
        }
    }
    static GraphicsPath Box(float x,float y,float w,float h,float r){
        float d=2*r;
        var p=new GraphicsPath();
        p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
        p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);
        p.CloseFigure();return p;
    }
    // A 64-unit canvas shared by all silhouettes.
    internal static void Paint(Graphics g,string kind,float x,float y,float size,Color color){
        var state=g.Save();
        try{
            g.TranslateTransform(x,y);g.ScaleTransform(size/64f,size/64f);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var outline=new Pen(color,2.1f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
            using(var fine=new Pen(Color.FromArgb(210,color),1.4f){StartCap=LineCap.Round,EndCap=LineCap.Round})
            using(var fill=new LinearGradientBrush(new Rectangle(0,0,64,64),Color.FromArgb(56,color),Color.FromArgb(12,color),90f))
            using(var dot=new SolidBrush(color))
            using(var soft=new SolidBrush(Color.FromArgb(158,color))){
                void Body(GraphicsPath p){g.FillPath(fill,p);g.DrawPath(outline,p);}
                void Shell(float a,float b,float w,float h,float r){using(var p=Box(a,b,w,h,r))Body(p);}
                void Pill(float a,float b,float w,float h){using(var p=Box(a,b,w,h,System.Math.Min(w,h)/2f))g.FillPath(dot,p);}
                void Circle(float a,float b,float r){g.FillEllipse(dot,a-r,b-r,2*r,2*r);}
                switch(kind){
                    case "mouse":
                        using(var p=new GraphicsPath()){
                            p.AddBezier(32,6,46,6,49,14,49,31);
                            p.AddBezier(49,31,49,48,45,58,32,58);
                            p.AddBezier(32,58,19,58,15,48,15,31);
                            p.AddBezier(15,31,15,14,18,6,32,6);
                            p.CloseFigure();Body(p);
                        }
                        Pill(30.5f,14,3,10);
                        g.DrawBezier(fine,21,44,22,50,26,53,31,53);break;
                    case "keyboard":
                        Shell(3,14,58,36,5);
                        for(int j=0;j<3;j++)for(int i=0;i<8;i++)
                            using(var k=Box(8+i*6.25f,20+6*j,4.2f,3.6f,1))g.FillPath(j==0?soft:dot,k);
                        Pill(8,39,5,3.6f);Pill(15,39,5,3.6f);Pill(22,39,20,3.6f);Pill(44,39,5,3.6f);Pill(51,39,5,3.6f);break;
                    case "controller":
                        using(var p=new GraphicsPath()){
                            p.AddBezier(32,15,24,15,20,10,13,16);
                            p.AddBezier(13,16,7,21,1,45,6,50);
                            p.AddBezier(6,50,12,56,18,44,22,41);
                            p.AddLine(22,41,42,41);
                            p.AddBezier(42,41,46,44,52,56,58,50);
                            p.AddBezier(58,50,63,45,57,21,51,16);
                            p.AddBezier(51,16,44,10,40,15,32,15);
                            p.CloseFigure();Body(p);
                        }
                        g.DrawEllipse(outline,14,21,7,7);g.DrawEllipse(outline,34,30,7,7);
                        g.DrawLine(outline,22,34,28,34);g.DrawLine(outline,25,31,25,37);
                        Circle(46,20.5f,1.65f);Circle(46,28.5f,1.65f);Circle(42,24.5f,1.65f);Circle(50,24.5f,1.65f);
                        Circle(32,21,2);break;
                    case "headphones":
                        g.DrawBezier(outline,10,36,7,11,19,7,32,7);
                        g.DrawBezier(outline,32,7,45,7,57,11,54,36);
                        g.DrawBezier(fine,14,24,16,7,48,7,50,24);
                        for(int side=0;side<2;side++){
                            var s=g.Save();g.TranslateTransform(side==0?16:48,43);g.RotateTransform(side==0?-10:10);
                            Shell(-8,-13,16,26,7);
                            float seam=side==0?3:-3;g.DrawLine(fine,seam,-8,seam,8);g.Restore(s);
                        }break;
                    case "earbuds":
                        for(int side=0;side<2;side++){
                            var s=g.Save();if(side==1){g.TranslateTransform(64,0);g.ScaleTransform(-1,1);}
                            using(var p=new GraphicsPath()){
                                p.AddBezier(10,24,10,12,20,10,25,15);
                                p.AddLine(25,15,29,17);p.AddLine(29,17,29,26);p.AddLine(29,26,24,28);
                                p.AddBezier(24,28,21,30,20,31,20,35);
                                p.AddLine(20,35,20,49);p.AddBezier(20,49,20,54,13,54,13,49);
                                p.AddLine(13,49,13,32);p.AddBezier(13,32,13,29,10,29,10,24);p.CloseFigure();Body(p);
                            }
                            g.DrawLine(fine,24,18,24,25);Pill(14,20,4,6);g.DrawLine(fine,14,47,19,47);g.Restore(s);
                        }break;
                    case "speaker":
                        using(var p=new GraphicsPath()){
                            p.AddBezier(32,10,48,10,55,19,55,34);
                            p.AddBezier(55,34,55,47,47,54,41,54);p.AddLine(41,54,23,54);
                            p.AddBezier(23,54,17,54,9,47,9,34);
                            p.AddBezier(9,34,9,19,16,10,32,10);p.CloseFigure();Body(p);
                        }
                        g.DrawEllipse(fine,17,12,30,9);
                        for(int j=0;j<5;j++)for(int i=-3;i<=3;i++)
                            g.FillEllipse(soft,31+5*i+(j%2)*2,26+j*4,1.9f,1.9f);
                        break;
                    case "trackpad":
                        Shell(5,12,54,40,6);g.DrawLine(fine,12,47,52,47);
                        g.DrawLine(outline,26,34,33,25);g.DrawLine(outline,33,34,40,25);break;
                    case "microphone":
                        Shell(21,6,22,34,11);
                        for(int j=0;j<3;j++){g.DrawLine(fine,22,17+j*5,26,17+j*5);g.DrawLine(fine,38,17+j*5,42,17+j*5);}
                        g.DrawLine(outline,14,26,14,29);g.DrawArc(outline,14,11,36,36,0,180);g.DrawLine(outline,50,26,50,29);
                        g.DrawLine(outline,32,47,32,56);g.DrawLine(outline,22,56,42,56);break;
                    default:
                        Shell(10,17,44,30,8);Circle(32,39,2);
                        g.DrawArc(outline,20,26,24,22,225,90);g.DrawArc(outline,25,32,14,10,225,90);break;
                }
            }
        }finally{g.Restore(state);}
    }
}
