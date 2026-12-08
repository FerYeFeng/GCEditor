using System;

namespace GCEditor
{
    // Audio and chart times have different origins. Clip before mapping into texture UVs.
    internal static class AudioWaveformGeometry
    {
        public static bool Window(double start,double span,double offset,double duration,
            out double left,out double right,out double u0,out double u1)
        {
            left=right=u0=u1=0;
            if(span<=0||duration<=0||!Finite(start)||!Finite(span)||!Finite(offset)||!Finite(duration))return false;
            double a=Math.Max(start,offset),b=Math.Min(start+span,offset+duration);
            if(b<=a)return false;
            left=(a-start)/span;right=(b-start)/span;
            u0=(a-offset)/duration;u1=(b-offset)/duration;
            return true;
        }
        static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);

        public static byte[] Raster(float[] peaks,int height)
        {
            if(peaks==null||peaks.Length==0||height<2)return Array.Empty<byte>();
            var pixels=new byte[checked(peaks.Length*height)];
            double center=(height-1)*.5;
            for(int x=0;x<peaks.Length;x++)
            {
                double peak=float.IsNaN(peaks[x])||float.IsInfinity(peaks[x])?0:Math.Max(0,Math.Min(1,peaks[x]));
                double half=peak*height*.45;
                if(half<=0)continue;
                for(int y=0;y<height;y++)
                {
                    double coverage=Math.Max(0,Math.Min(1,half+.5-Math.Abs(y-center)));
                    pixels[y*peaks.Length+x]=(byte)Math.Round(coverage*255);
                }
            }
            return pixels;
        }
    }
}
