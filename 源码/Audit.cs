// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EpsReader
{
    internal sealed class Audit
    {
        public sealed class Region
        {
            public Rect Box;
            public double Ratio;
            public bool Estimated;
            public Region(double x, double y, double w, double h, double ratio)
            { Box = new Rect(x,y,w,h); Ratio = ratio; }
        }
        public readonly List<Region> Text = new List<Region>(), Lines = new List<Region>();
        public readonly List<Region> Substituted = new List<Region>();
        public bool EstimateText, EstimateLine, Partial;
        public double? Pixels;

        public void Read(string path)
        {
            foreach (string row in File.ReadLines(path))
            {
                var fields = row.Split('\t');
                if (fields[0]=="P") { Partial=true; continue; }
                var a = fields.Skip(1).Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray();
                if (fields[0]=="D") Pixels=a[0];
                else (fields[0]=="F"?Substituted:fields[0]=="T"?Text:Lines).Add(new Region(a[0],a[1],a[2],a[3],a[4]));
            }
        }
        void Add(List<Region> list, Region r)
        {
            if(list.Count<2048) list.Add(r);
            else { Partial=true; if(list[0].Ratio>r.Ratio) list[0]=r; }
        }

        // Analyze a bounded preview on the inspection worker. No OCR or font downloads.
        public void Scan(BitmapSource src, CancellationToken token)
        {
            EstimateText=Text.Count==0;
            EstimateLine=Lines.Count==0;
            // Object runs and raster labels may coexist on the same page.
            bool mixed = !EstimateText;
            double scale=1800.0/Math.Max(src.PixelWidth,src.PixelHeight);
            if(scale<1) src=new TransformedBitmap(src,new ScaleTransform(scale,scale));
            int w=src.PixelWidth,h=src.PixelHeight,n=w*h;
            if(w<8||h<8) return;
            // After conversion to gray, reuse the BGRA buffer as the flood-fill queue.
            var stack=new int[n];
            new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0).CopyPixels(stack,w*4,0);
            var gray=new byte[n];
            var ink=new byte[n];
            double bg=0,min=255,max=0;
            for(int i=0;i<n;i++)
            {
                int p=stack[i], l=((p&255)*29+((p>>8)&255)*150+((p>>16)&255)*77)>>8;
                gray[i]=(byte)(255-(255-l)*((p>>24)&255)/255);
                min=Math.Min(min,gray[i]); max=Math.Max(max,gray[i]);
                if(i%w==0||i%w==w-1||i<w||i>=n-w) bg+=gray[i];
            }
            bg/=2*(w+h)-4;
            double contrast=bg<128?max-bg:bg-min;
            if(contrast<24)return;
            double threshold=Math.Min(55,contrast*.28);
            for(int i=0;i<n;i++) ink[i]=(byte)((bg<128?gray[i]-bg:bg-gray[i])>threshold?1:0);
            // Mask parsed glyphs before grouping the remaining connected components.
            // Bound the masking work on adversarial documents with overlapping spans.
            long cleared=0;
            foreach(var span in Text)
            {
                var box=span.Box;
                int l=Math.Max(0,(int)Math.Floor(box.Left*w)-1),r=Math.Min(w,(int)Math.Ceiling(box.Right*w)+1);
                int t=Math.Max(0,(int)Math.Floor(box.Top*h)-1),b=Math.Min(h,(int)Math.Ceiling(box.Bottom*h)+1);
                if(r<=l||b<=t) continue;
                cleared+=(long)(r-l)*(b-t);
                if(cleared>4L*n){Partial=true;return;}
                for(int row=t;row<b;row++)Array.Clear(ink,row*w+l,r-l);
            }
            var glyphs=new List<Glyph>();
            for(int i=0;i<n;i++)
            {
                if((i&16383)==0) token.ThrowIfCancellationRequested();
                if(ink[i]==0) continue;
                int head=0,end=1,l=w,r=0,t=h,b=0;
                ink[i]=0; stack[0]=i;
                while(head<end)
                {
                    if((head&16383)==0) token.ThrowIfCancellationRequested();
                    int pos=stack[head++],x=pos%w,y=pos/w;
                    l=Math.Min(l,x);r=Math.Max(r,x);t=Math.Min(t,y);b=Math.Max(b,y);
                    for(int j=Math.Max(0,y-1);j<=Math.Min(h-1,y+1);j++)
                        for(int p=j*w+Math.Max(0,x-1),last=j*w+Math.Min(w-1,x+1);p<=last;p++)
                            if(ink[p]!=0){ink[p]=0;stack[end++]=p;}
                }
                int u=r-l+1,v=b-t+1;
                if(Math.Max(u,v)>=26 && Math.Max(u,v)>=12*Math.Min(u,v) && end>.65*u*v)
                {
                    if(EstimateLine) Add(Lines,new Region((double)l/w,(double)t/h,(double)u/w,(double)v/h,RuleWidth(gray,w,h,bg,contrast,l,r,t,b)/w));
                    continue;
                }
                if(EstimateLine && Math.Max(u,v)>=49 && Math.Min(u,v)>2)
                {
                    double width=FittedWidth(gray,w,h,bg,contrast,l,r,t,b,stack,end);
                    if(width>0)
                    {
                        Add(Lines,new Region((double)l/w,(double)t/h,(double)u/w,(double)v/h,width/w));
                        continue;
                    }
                }
                if(v<5||v>Math.Min(150,h*.26)||u<2||u>v*3.2||u<v*.1||end<.09*u*v||end>.92*u*v)continue;
                if(glyphs.Count>=10000){Partial=true;return;}
                glyphs.Add(new Glyph {Left=l,Top=t,Right=r,Bottom=b,Area=end});
            }
            ReadText(glyphs,w,h,gray,bg,threshold);
            if(mixed)EstimateText=Text.OrderBy(r=>r.Ratio).First().Estimated;
        }

        // Sample the middle of straight rules to exclude their caps. Integrate
        // grayscale coverage instead of counting both antialiased edges as ink.
        static double RuleWidth(byte[] gray,int w,int h,double bg,double contrast,int l,int r,int t,int b)
        {
            bool vertical=b-t>r-l;
            int stride=vertical?1:w, start=vertical?t:l, end=vertical?b:r;
            int low=vertical?l:t, high=vertical?r:b, max=vertical?w:h;
            int lo=Math.Max(0,low-1),hi=Math.Min(max-1,high+1);
            double sum=0,peak=0;
            int n=0;
            for(int a=start+2;a<=end-2;a+=(int)Math.Ceiling((end-start)/80.0))
            {
                int offset=vertical?a*w:a;
                n++;
                for(int k=lo;k<=hi;k++)
                {
                    double d=Math.Abs(gray[offset+k*stride]-bg);
                    if(d>5)sum+=d;
                    peak=Math.Max(peak,d);
                }
            }
            double full=high-low>=2?peak:contrast;
            return Math.Min(high-low+1,sum/(n*Math.Max(1,full)));
        }

        // Least-squares fit in the major direction, followed by a residual
        // check so that axes, curves and other shapes cannot act as a rule.
        static double FittedWidth(byte[] gray,int w,int h,double bg,double contrast,
            int l,int r,int t,int b,int[] stack,int count)
        {
            bool vert=b-t>r-l;
            int start=vert?t:l, span=vert?b-t:r-l;
            if(span<48 || count<span || count>span*8)return 0;
            double center=start+span*.5,xx=0,xy=0,mx=0,my=0;
            for(int j=0;j<count;j++)
            {
                int p=stack[j],x=p%w,y=p/w;
                double a=(vert?y:x)-center,z=vert?x:y;
                xx+=a*a; xy+=a*z; mx+=a; my+=z;
            }
            double slope=(xy-mx*my/count)/(xx-mx*mx/count),offset=(my-slope*mx)/count;
            if(double.IsNaN(slope)||Math.Abs(slope)>1.05)return 0;
            double radius=count*.55/span+.65;
            for(int j=0;j<count;j++)
            {
                int p=stack[j],x=p%w,y=p/w;
                if(Math.Abs((vert?x:y)-offset-slope*((vert?y:x)-center))>radius)return 0;
            }
            double sum=0,peak=0;
            int samples=0;
            for(int a=start+2;a<=start+span-2;a+=(int)Math.Ceiling(span/80.0))
            {
                double mid=offset+slope*(a-center);
                int hi=Math.Min((vert?w:h)-1,(int)Math.Ceiling(mid+radius));
                for(int k=Math.Max(0,(int)Math.Floor(mid-radius));k<=hi;k++)
                {
                    double d=Math.Abs(gray[vert?a*w+k:k*w+a]-bg);
                    if(d>5)sum+=d;
                    peak=Math.Max(peak,d);
                }
                samples++;
            }
            return sum/(Math.Sqrt(1+slope*slope)*samples*Math.Max(1,count>span*2?peak:contrast));
        }

        sealed class Glyph
        {
            public int Left,Right,Top,Bottom,Area;
            public int Width { get { return Right-Left+1; } }
            public int Height { get { return Bottom-Top+1; } }
            public double Mid { get { return (Top+Bottom)*.5; } }
        }

        // Collect glyphs of different heights on the same line. A fragment of
        // lowercase letters should not set the minimum for a mixed-case label.
        void ReadText(List<Glyph> glyphs,int w,int h,byte[] gray,double bg,double threshold)
        {
            glyphs.Sort((a,b)=>a.Mid.CompareTo(b.Mid));
            var rows=new List<List<Glyph>>();
            foreach(var a in glyphs)
            {
                List<Glyph> row=null;
                for(int j=rows.Count-1;j>=0 && a.Mid-rows[j][0].Mid<=a.Height*.7;j--)
                {
                    var p=rows[j][0];
                    double tallest=Math.Max(a.Height,p.Height);
                    if(Math.Min(a.Height,p.Height)>=.52*tallest && a.Mid-p.Mid<=.33*tallest)
                    { row=rows[j]; break; }
                }
                if(row==null)rows.Add(row=new List<Glyph>());
                row.Add(a);
            }
            foreach(var group in rows)
            {
                group.Sort((a,b)=>a.Left.CompareTo(b.Left));
                for(int i=0;i<group.Count;)
                {
                    int start=i;
                    var first=group[i++];
                    int l=first.Left,r=first.Right,t=first.Top,bottom=first.Bottom,v=first.Height;
                    while(i<group.Count && group[i].Left-r<=v*1.65)
                    {
                        var a=group[i++];
                        r=Math.Max(r,a.Right); t=Math.Min(t,a.Top);
                        bottom=Math.Max(bottom,a.Bottom); v=Math.Max(v,a.Height);
                    }
                    int n=i-start;
                    if(n<(EstimateText?2:4)||r-l<1.05*v||bottom-t>1.65*v)continue;
                    if(n==2)
                    {
                        var other=group[start+1];
                        if(Math.Min(first.Height,other.Height)<v*.82||other.Left-first.Right>v*.5||
                            Math.Abs(first.Area-other.Area)<first.Area*.08||first.Width>v||other.Width>v)continue;
                    }
                    var run=group.GetRange(start,n);
                    int overlap=0,spacing=run[1].Left-l;
                    bool markers=n>=4;
                    for(int j=1;j<n;j++)
                    {
                        var a=run[j];
                        if(a.Left<run[j-1].Right-a.Width*.25)overlap++;
                        markers &= Math.Abs(a.Height-first.Height)<=1 && Math.Abs(a.Width-first.Width)<=1 &&
                            Math.Abs(a.Area-first.Area)<=first.Area*.04 && Math.Abs(a.Left-l-j*spacing)<=1;
                    }
                    if(markers || overlap>=n*.3)continue;
                    var heights=run.Select(a=>a.Height).OrderByDescending(x=>x).ToArray();
                    bool mixed=heights[n-1]<heights[0]*.82;
                    int tall=heights[(int)(n*(mixed ? .1:.25))];
                    int square=run.Count(a=>a.Width>=a.Height*.78&&a.Width<=a.Height*1.18&&a.Height>=tall*.84);
                    // Test interior stroke complexity to separate ideographs and capitals.
                    int complex=0;
                    if(square>=n*.3)foreach(var a in run)
                    {
                        for(int j=1;j<=5;j++)
                        {
                            int offset=(a.Top+a.Height*j/6)*w, strokes=0;
                            bool last=false;
                            for(int x=a.Left;x<=a.Right;x++)
                            {
                                bool on=Math.Abs(gray[offset+x]-bg)>threshold;
                                if(on&&!last)strokes++;
                                last=on;
                            }
                            if(strokes>=4){complex++;break;}
                        }
                    }
                    bool wide=complex>=Math.Max(2,n*.20);
                    double cap=tall,ratio=wide ? .93 : .735;
                    // Use the line baseline to exclude the portions of brackets
                    // and descending letters below the normal capital height.
                    if(mixed&&!wide&&n>=4)
                    {
                        int baseline=run.Select(a=>a.Bottom).OrderBy(x=>x).ElementAt(n/2);
                        cap=Math.Min(heights[0],baseline-t+1);
                        bool lowerOnly=cap<tall*.82&&run.Any(a=>a.Height==tall&&a.Width<=tall)&&
                            run.Count(a=>a.Top<=t+1)>=n*.8;
                        var lower=heights.Where(x=>x<cap*.88&&x>=cap*.55).ToArray();
                        bool highX=lower.Length>0&&lower[lower.Length/2]>=cap*.75;
                        ratio=lowerOnly ? .54 : highX ? .735 : .68;
                        if(!lowerOnly&&cap<tall*.65)cap=tall;
                    }
                    double size=(cap-(mixed&&!wide&&cap>=13 ? .4 : .65))/ratio;
                    Add(Text,new Region((double)l/w,(double)t/h,(double)(r-l+1)/w,(double)(bottom-t+1)/h,size/w){Estimated=true});
                }
            }
        }

        public sealed class Result
        {
            public Region First;
            public List<Region> Small, Fine;
            public double? Size, Stroke, Density;
            public bool Low, ReviewSize;
        }
        public Result Assess(double mm, double pt, double line, double dpi)
        {
            double k=mm*72/25.4;
            var first=Text.OrderBy(r=>r.Ratio).FirstOrDefault();
            var thin=Lines.OrderBy(r=>r.Ratio).FirstOrDefault();
            return new Result {
                ReviewSize=Text.Any(r=>r.Estimated && Math.Abs(r.Ratio*k-pt)<=.55),
                First=first, Size=first==null?(double?)null:first.Ratio*k, Stroke=thin==null?(double?)null:thin.Ratio*k,
                Density=Pixels*25.4/mm, Low=Pixels*25.4/mm<dpi,
                Small=Text.Where(r=>r.Ratio*k<pt).ToList(), Fine=Lines.Where(r=>r.Ratio*k<line).ToList()
            };
        }
        public static string Value(double? n,bool estimated)
        {
            return !n.HasValue?Language.T("未检出","Unknown"):
                (estimated?Language.T("估算 ","Est. "):"")+n.Value.ToString("0.00")+" pt";
        }
    }
}
