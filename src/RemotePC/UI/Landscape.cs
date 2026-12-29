using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Globalization;

namespace RemotePC.UI;

// Original vector landscape for the disconnected state. No network or desktop capture.
internal static class Landscape
{
    static SolidColorBrush B(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    static LinearGradientBrush Gradient(string a,string b) => new(B(a).Color,B(b).Color,new Point(0,0),new Point(0,1));
    static void Shape(DrawingContext d, Brush fill,string data) => d.DrawGeometry(fill,null,Geometry.Parse(data));
    static void Tree(DrawingContext d, Random rng,double x,double y,double h,Brush brush)
    {
        var g = new StreamGeometry();
        using (var c=g.Open())
        {
            c.BeginFigure(new(x,y-h),true,true);
            for (int i=1;i<=9;i++)
            {
                double w=h*(i+1)*0.014;
                c.LineTo(new(x-w*(.8+rng.NextDouble()*.35), y-h+i*h*.105),false,false);
                c.LineTo(new(x-w*.45,y-h+i*h*.094),false,false);
            }
            c.LineTo(new(x,y+h*.08),false,false);
            for(int i=9;i>0;i--)
            {
                double w=h*(i+1)*0.014;
                c.LineTo(new(x+w*(.8+rng.NextDouble()*.35),y-h+i*h*.105),false,false);
                c.LineTo(new(x+w*.38,y-h+(i-1)*h*.097),false,false);
            }
        }
        g.Freeze(); d.DrawGeometry(brush,null,g);
    }

    static void Ridge(DrawingContext d,Random rng,Brush b,int[] heights,int trees)
    {
        var pts=new List<Point>();
        double Y(double x) {
            double dx=x*(heights.Length-1)/1200;
            int ix=Math.Min((int)dx,heights.Length-2);
            return heights[ix]+(dx-ix)*(heights[ix+1]-heights[ix]);
        }
        for(int x=0;x<=1200;x+=3)
            pts.Add(new(x,Y(x)+rng.Next(-3,3)));
        var g=new StreamGeometry();
        using(var c=g.Open()){
            c.BeginFigure(new(0,700),true,true);c.PolyLineTo(pts,false,false);c.LineTo(new(1200,700),false,false);
        }
        d.DrawGeometry(b,null,g);
        if (trees>0) for(int x=0;x<1200;x+=rng.Next(2,6)){
            double height=(.15+.85*Math.Pow(rng.NextDouble(),2))*trees;
            Tree(d,rng,x,Y(x)+height*.09,height,b);
        }
    }

    public static ImageSource Draw()
    {
        var rng = new Random(1995);
        var v = new DrawingVisual();
        using (var d=v.RenderOpen())
        {
            var sky=Gradient("#09233E","#E2CDA5");
            sky.GradientStops.Add(new(B("#145674").Color,.33));
            sky.GradientStops.Add(new(B("#53B3AE").Color,.63));
            d.DrawRectangle(sky,null,new(0,0,1200,680));
            for(int i=0;i<190;i++) {
                var r=rng.NextDouble()*1.2+.35;
                d.DrawEllipse(B("#8FD3F6FF"),null,new(rng.Next(1200),rng.Next(275)),r,r);
            }
            d.DrawEllipse(new RadialGradientBrush(B("#67FFEAC4").Color,B("#00FFF0AD").Color),null,new(795,234),240,240);
            d.DrawEllipse(Gradient("#FFF9DB","#FFDFAC"),null,new(795,234),58,58);
            Shape(d,B("#21CAE8E8"),"M650 102 L925 97 986 90 1107 86 978 103Z M0 195 L285 189 357 196 501 198 0 204Z M680 246 L885 236 979 244Z");
            Shape(d,B("#608D9D"),"M0 290 L60 257 104 286 205 190 251 245 265 228 373 315 425 302 515 362 581 305 605 320 689 276 790 327 895 248 945 261 1060 185 1200 328 1200 610 0 610Z");
            Shape(d,B("#AECAC9"),"M205 190 L175 255 207 230 245 277 232 248 258 257Z M1060 185 L1000 267 1052 238 1073 269 1077 227 1145 278Z M895 248 L852 288 907 267 939 272Z");
            Shape(d,Gradient("#326581","#629C9B"),"M0 352 L175 306 215 265 260 244 290 199 310 205 366 161 427 234 446 223 499 289 515 280 574 346 610 333 684 399 740 355 762 362 805 322 832 329 970 229 1018 283 1044 266 1200 360 1200 640 0 640Z");
            Shape(d,B("#89B9BF"),"M366 161 L349 232 365 213 427 294 404 240 437 255Z M290 199 L278 243 298 228 314 247 307 222 336 208Z M446 223 L439 255 451 248 488 291Z M970 229 L920 300 962 277 1002 311 984 272 1018 283Z");
            Shape(d,B("#23516E"),"M0 240 L64 293 122 286 165 336 245 284 338 237 398 314 494 376 546 357 646 432 790 357 849 371 930 311 1001 374 1112 291 1200 296 1200 625 0 625Z");
            Shape(d,B("#386C80"),"M338 237 L314 306 355 289 400 348 426 345 376 284Z M930 311 L894 363 926 341 964 373Z");
            Ridge(d,rng,B("#19465D"),[322,326,377,367,411,425,449,417,390,338,323,329,271],26);
            d.DrawRectangle(Gradient("#4F9B9D","#143952"),null,new(0,447,1200,245));
            for(int i=0;i<170;i++)
            {
                var y=rng.Next(450,646);
                var x=795+(rng.NextDouble()-.5)*(y-360)*1.2;
                d.DrawRectangle(B("#41FFDBAD"),null,new(x,y,rng.Next(8,65),rng.NextDouble()*2));
            }
            for(int i=0;i<125;i++)
                d.DrawRectangle(B("#284FD4C5"),null,new(rng.Next(1200),rng.Next(450,670),rng.Next(15,125),1));
            Shape(d,B("#133A50"),"M0 273 L154 338 300 403 432 437 551 446 620 459 0 480Z M1200 312 L981 418 878 450 1200 452Z");
            Ridge(d,rng,B("#102F42"),[332,403,449,483,510,545,593,612,634,610,558,502,461,397,337],55);
            Ridge(d,rng,B("#0A2232"),[397,466,507,502,551,612,666,687,682,639,589,511,451],73);
            foreach (var x in new[]{9,34,78,154,246,1002,1062,1130,1169,1198})
                Tree(d,rng,x,580,100+rng.Next(27,135),B("#081D2B"));
            Ridge(d,rng,B("#081D2B"),[494,540,557,586,630,685,692,636,587,556,520],29);
            foreach (var p in new[]{(597,169,1.0),(647,156,.7),(671,183,.53),(555,184,.49)})
            {
                d.PushTransform(new TranslateTransform(p.Item1,p.Item2));d.PushTransform(new ScaleTransform(p.Item3,p.Item3));
                Shape(d,B("#102F42"),"M-21 -7 Q-9 -8 0 0 Q6 -8 20 -10 Q8 -5 0 5 Q-7 -2 -21 -7 Z");d.Pop();d.Pop();
            }
        }
        var output = new RenderTargetBitmap(1200,675,96,96,PixelFormats.Pbgra32);
        output.Render(v);output.Freeze();
        return output;
    }
}
