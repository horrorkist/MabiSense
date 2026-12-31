using System;
using System.Windows;
using System.Windows.Media.Imaging;

namespace GameOverlayCapture.Services;

internal static class EffectRegion
{
    // On a dim scene the translucent panel may only remove a few luminance levels.
    // Require a substantial relative drop and a longer continuous edge in that case.
    internal static bool DimEdge(int outside,int delta)=>delta>=3 && outside<=40 && delta*4>=outside;

    // Only inspect a small margin around the user's drag. Find a long darkening
    // step towards the panel rather than assuming a particular background color.
    internal static Int32Rect? Refine(BitmapSource image,Int32Rect box)
    {
        if(box.Width<40 || box.Height<14 || box.Width>2100 || box.Height>1500) return null;
        const int margin=24;
        int x=Math.Max(0,box.X-margin),y=Math.Max(0,box.Y-margin);
        int w=Math.Min(image.PixelWidth,box.X+box.Width+margin)-x;
        int h=Math.Min(image.PixelHeight,box.Y+box.Height+margin)-y;
        var data=new byte[w*h*4];
        image.CopyPixels(new(x,y,w,h),data,4*w,0);
        int Bright(int px,int py)
        {
            int i=((py-y)*w+px-x)*4;
            return (data[i]+2*data[i+1]+data[i+2])/4;
        }
        int found=0;
        int Side(bool horizontal,int origin,int direction)
        {
            int low=horizontal?y:x,high=low+(horizontal?h:w);
            int best=0,result=origin;
            int radius=Math.Min(margin-2,(horizontal?box.Height:box.Width)/3);
            for(int at=Math.Max(low+1,origin-radius);at<=Math.Min(high-1,origin+radius);at++)
            {
                int count=0,dim=0,score=0;
                for(int k=3;k<=37;k++)
                {
                    int u=(horizontal?box.X:box.Y)+(horizontal?box.Width:box.Height)*k/40;
                    int before=horizontal?Bright(u,at-1):Bright(at-1,u);
                    int after=horizontal?Bright(u,at):Bright(at,u);
                    int delta=direction*(before-after);
                    if(delta>=9) {count++;score+=Math.Min(delta,50);}
                    else if(DimEdge(direction>0?before:after,delta)) {dim++;score+=delta;}
                }
                if((count>=21 || count+dim>=27) && score>best) {best=score;result=at;}
            }
            if(best>0) found++;
            return result;
        }
        int left=Side(false,box.X,1),right=Side(false,box.X+box.Width,-1);
        int top=Side(true,box.Y,1),bottom=Side(true,box.Y+box.Height,-1);
        if(found<3 || right-left<32 || bottom-top<12) return null;
        return new(left,top,right-left,bottom-top);
    }
}
