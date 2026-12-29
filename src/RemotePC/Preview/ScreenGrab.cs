using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RemotePC.Preview;

internal sealed record ScreenFrame(byte[] Jpeg, int Width, int Height);

/// <summary>Small, on-demand primary display preview. Never used for the game or to send input.</summary>
internal sealed class ScreenGrab
{
    readonly object _gate = new();
    ScreenFrame? _last;
    long _lastAt;
    public ScreenFrame Capture()
    {
        lock (_gate)
        {
            if (_last != null && Environment.TickCount64 - _lastAt < 350) return _last;
            var width = GetSystemMetrics(0);
            var height = GetSystemMetrics(1);
            var desktop = OpenInputDesktop(0,false,0x0001);
            if (desktop == IntPtr.Zero || width < 1 || height < 1)
            {
                if (desktop != IntPtr.Zero) CloseDesktop(desktop);
                return new([],0,0);
            }
            CloseDesktop(desktop);
            IntPtr screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return new([],0,0);
            var scale = Math.Min(1,Math.Min(768.0/width,432.0/height));
            int w = Math.Max(1,(int)(width*scale)), h = Math.Max(1,(int)(height*scale));
            using var bmp = new Bitmap(w,h,PixelFormat.Format24bppRgb);
            try
            {
                using var g = Graphics.FromImage(bmp);
                var dc = g.GetHdc();
                try
                {
                    SetStretchBltMode(dc,4);
                    SetBrushOrgEx(dc,0,0,IntPtr.Zero);
                    if (!StretchBlt(dc,0,0,w,h,screen,0,0,width,height,0x00CC0020))
                        return new([],0,0);
                }
                finally { g.ReleaseHdc(dc); }
            }
            finally { ReleaseDC(IntPtr.Zero,screen); }
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Jpeg);
            _lastAt = Environment.TickCount64;
            return _last = new(ms.ToArray(),width,height);
        }
    }
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(int flags,bool inherit,int access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc,int x,int y,IntPtr prev);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int sx,int sy,int sw,int sh,uint op);
}
