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
            public Region(double x, double y, double w, double h, double ratio)
            { Box = new Rect(x,y,w,h); Ratio = ratio; }
        }
        public readonly List<Region> Text = new List<Region>(), Lines = new List<Region>();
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
                else (fields[0]=="T"?Text:Lines).Add(new Region(a[0],a[1],a[2],a[3],a[4]));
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
            if (!EstimateText && !EstimateLine) return;
            double scale=1800.0/Math.Max(src.PixelWidth,src.PixelHeight);
            if(scale<1) src=new TransformedBitmap(src,new ScaleTransform(scale,scale));
            int w=src.PixelWidth,h=src.PixelHeight,n=w*h;
            if(w<8||h<8) return;
            var bytes=new byte[4*n];
            new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0).CopyPixels(bytes,w*4,0);
            var ink=new byte[n];
            var stack=new int[n];
            double bg=0;
            for(int i=0;i<n;i++)
            {
                int k=i*4, l=(bytes[k]*29+bytes[k+1]*150+bytes[k+2]*77)>>8;
                ink[i]=(byte)(255-(255-l)*bytes[k+3]/255);
                if(i%w==0||i%w==w-1||i<w||i>=n-w) bg+=ink[i];
            }
            bg/=2*(w+h)-4;
            for(int i=0;i<n;i++) ink[i]=(byte)((bg<128?ink[i]>bg+55:ink[i]<bg-55)?1:0);
            var groups=new Dictionary<int,List<Rect>>();
            int count=0;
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
                    if(EstimateLine) Add(Lines,new Region((double)l/w,(double)t/h,(double)u/w,(double)v/h,(double)Math.Min(u,v)/w));
                    continue;
                }
                if(!EstimateText||v<5||v>Math.Min(150,h*.26)||u<2||u>v*1.6||u<v*.1||end<.09*u*v||end>.92*u*v)continue;
                if(++count>10000){Partial=true;return;}
                int band=(int)Math.Round(Math.Log(v,2)*2);
                double unit=Math.Max(2,Math.Round(Math.Pow(2,band*.5)*.32));
                int key=band*2048+(int)Math.Floor(b/unit+.5);
                List<Rect> group;
                if(!groups.TryGetValue(key,out group))groups.Add(key,group=new List<Rect>());
                group.Add(new Rect(l,t,u,v));
            }
            foreach(var group in groups.Values)
            {
                group.Sort((a,b)=>a.X.CompareTo(b.X));
                for(int i=0;i<group.Count;)
                {
                    var box=group[i++]; double v=box.Height; int num=1;
                    while(i<group.Count && group[i].Left-box.Right+1<=v*1.65)
                    {
                        v=Math.Max(v,group[i].Height); box.Union(group[i++]); num++;
                    }
                    if(num>=3 && box.Width-1>=1.05*v && box.Height-1<=1.6*v)
                        Add(Text,new Region(box.X/w,box.Y/h,box.Width/w,box.Height/h,v/(.72*w)));
                }
            }
        }

        public sealed class Result
        {
            public Region First;
            public List<Region> Small, Fine;
            public double? Size, Stroke, Density;
            public bool Low;
        }
        public Result Assess(double mm, double pt, double line, double dpi)
        {
            double k=mm*72/25.4;
            var first=Text.OrderBy(r=>r.Ratio).FirstOrDefault();
            var thin=Lines.OrderBy(r=>r.Ratio).FirstOrDefault();
            return new Result {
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
