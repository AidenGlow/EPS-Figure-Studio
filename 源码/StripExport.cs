// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EpsReader
{
    // Copy WIC scanlines on demand. Never allocate a second full-sized frame.
    internal static class StripExport
    {
        internal static bool TrySave(BitmapSource image, double dx, double dy, string path, string codec, CancellationToken token)
        {
            int w=image.PixelWidth, h=image.PixelHeight;
            if ((long)w*h<4000000 || (codec!="png" && codec!="tif")) return false;
            var fmt=image.Format;
            int n=fmt==PixelFormats.Gray8?1:fmt==PixelFormats.Bgra32?4:
                fmt==PixelFormats.Rgb24 || fmt==PixelFormats.Bgr24?3:0;
            if(n==0)return false;
            ExportLayout.CheckRaster(w,h);
            int stride=w*n, rows=Math.Min(256,2097152/stride);
            byte[] buffer=new byte[stride*rows];
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var output=new BinaryWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536))){
                    bool png=codec=="png";
                    var offsets=new int[(h+rows-1)/rows];
                    var sizes=new int[offsets.Length];
                    if(png){
                        output.Write(new byte[]{137,80,78,71,13,10,26,10});
                        using(var header=new MemoryStream()){
                            Big(header,w);Big(header,h);header.Write(new byte[]{8,(byte)(n==1?0:n==3?2:6),0,0,0},0,5);
                            Chunk(output.BaseStream,"IHDR",header.ToArray(),0,(int)header.Length);
                            header.SetLength(0);
                            Big(header,(int)Math.Round(dx/.0254));Big(header,(int)Math.Round(dy/.0254));header.WriteByte(1);
                            Chunk(output.BaseStream,"pHYs",header.ToArray(),0,9);
                        }
                    }else output.Write(0L);
                    using(var sink=new Payload(output.BaseStream,png)){
                        for(int y=0;y<h;y+=rows){
                            token.ThrowIfCancellationRequested();
                            int lines=Math.Min(rows,h-y),length=lines*stride;
                            image.CopyPixels(new Int32Rect(0,y,w,lines),buffer,stride,0);
                            if(fmt==PixelFormats.Bgra32 || fmt==PixelFormats.Bgr24)
                                for(int i=0;i<length;i+=n){byte t=buffer[i];buffer[i]=buffer[i+2];buffer[i+2]=t;}
                            int k=y/rows;
                            offsets[k]=checked((int)output.BaseStream.Position);
                            if(!png || y==0)sink.Begin();
                            if(png){
                                for(int i=0;i<length;i+=stride){
                                    sink.Add(Filter,0,1);sink.Add(buffer,i,stride);
                                }
                            }else sink.Add(buffer,0,length);
                            if(!png || y+lines==h)sink.End();
                            sizes[k]=(int)output.BaseStream.Position-offsets[k];
                        }
                    }
                    if(png)Chunk(output.BaseStream,"IEND",Filter,0,0);
                    else Directory(output,w,h,dx,dy,n,rows,offsets,sizes);
                }
                token.ThrowIfCancellationRequested();
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
            return true;
        }

        static void Directory(BinaryWriter b,int w,int h,double dx,double dy,int n,int rows,int[] offsets,int[] sizes)
        {
            if(b.BaseStream.Position%2!=0)b.Write((byte)0);
            int bits=(int)b.BaseStream.Position;
            for(int i=0;i<n;i++)b.Write((ushort)8);
            int res=(int)b.BaseStream.Position;
            b.Write((int)Math.Round(dx*1000));b.Write(1000);b.Write((int)Math.Round(dy*1000));b.Write(1000);
            int table=(int)b.BaseStream.Position,count=offsets.Length;
            foreach(int x in offsets)b.Write(x);
            foreach(int x in sizes)b.Write(x);
            int ifd=(int)b.BaseStream.Position;
            b.Write((ushort)(n==4?13:12));
            Action<int,int,int,int> tag=(id,type,num,val)=>{
                b.Write((ushort)id);b.Write((ushort)type);b.Write(num);b.Write(val);
            };
            tag(256,4,1,w);tag(257,4,1,h);tag(258,3,n,n==1?8:bits);
            tag(259,3,1,8);tag(262,3,1,n==1?1:2);tag(273,4,count,count==1?offsets[0]:table);
            tag(277,3,1,n);tag(278,4,1,rows);tag(279,4,count,count==1?sizes[0]:table+count*4);
            tag(282,5,1,res);tag(283,5,1,res+8);tag(296,3,1,2);
            if(n==4)tag(338,3,1,2);
            b.Write(0);b.BaseStream.Position=0;b.Write(0x002a4949);b.Write(ifd);
        }
        static readonly byte[] Filter={0};
        static void Big(Stream s,int i){
            s.WriteByte((byte)(i>>24));s.WriteByte((byte)(i>>16));s.WriteByte((byte)(i>>8));s.WriteByte((byte)i);
        }
        static readonly uint[] Table=MakeTable();
        static uint[] MakeTable(){
            var table=new uint[256];
            for(uint x=0;x<256;x++){
                uint c=x;
                for(int i=0;i<8;i++)c=(c>>1)^((c&1)==0?0:0xedb88320u);
                table[x]=c;
            }
            return table;
        }
        static void Chunk(Stream s,string name,byte[] data,int off,int count){
            Big(s,count);
            uint c=0xffffffff;
            foreach(char t in name){s.WriteByte((byte)t);c=Table[(byte)(c^t)]^(c>>8);}
            s.Write(data,off,count);
            for(int i=off;i<off+count;i++)c=Table[(byte)(c^data[i])]^(c>>8);
            Big(s,unchecked((int)~c));
        }
        // .NET Framework DeflateStream writes raw DEFLATE. Wrap it in RFC 1950.
        sealed class Payload : Stream
        {
            readonly Stream output;
            readonly bool png;
            DeflateStream compressor;
            uint a,b;
            internal Payload(Stream output,bool png){this.output=output;this.png=png;}
            internal void Begin(){
                a=1;b=0;Write(new byte[]{120,1},0,2);
                compressor=new DeflateStream(this,CompressionLevel.Fastest,true);
            }
            internal void Add(byte[] data,int off,int count){
                compressor.Write(data,off,count);
                int end=off+count;
                while(off<end){
                    int last=Math.Min(end,off+5552);
                    while(off<last){a+=data[off++];b+=a;}
                    a%=65521;b%=65521;
                }
            }
            internal void End(){
                compressor.Dispose();compressor=null;
                Write(new byte[]{(byte)(b>>8),(byte)b,(byte)(a>>8),(byte)a},0,4);
            }
            protected override void Dispose(bool disposing){
                if(disposing&&compressor!=null)compressor.Dispose();
                base.Dispose(disposing);
            }
            public override void Write(byte[] d,int o,int n){
                if(png)Chunk(output,"IDAT",d,o,n);
                else output.Write(d,o,n);
            }
            public override bool CanRead{get{return false;}}
            public override bool CanSeek{get{return false;}}
            public override bool CanWrite{get{return true;}}
            public override long Length{get{throw new NotSupportedException();}}
            public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}
            public override void Flush(){output.Flush();}
            public override long Seek(long x,SeekOrigin origin){throw new NotSupportedException();}
            public override void SetLength(long x){throw new NotSupportedException();}
            public override int Read(byte[] d,int o,int n){throw new NotSupportedException();}
        }
    }
}
