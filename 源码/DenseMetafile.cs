// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Threading;
using Gdi = System.Drawing;

namespace EpsReader
{
    // EMF+ Dual stores a legacy drawing between an EMF+ draw and GetDC.
    // Dense arrow plots switch DC thousands of times just to select a
    // temporary brush. Batch consecutive EMF+ line / polygon draws for
    // GDI+ playback only. Never use this private stream for vector output.
    internal static class DenseMetafile
    {
        static int Int(byte[] b,int p) { return BitConverter.ToInt32(b,p); }

        static int Next(byte[] b,int p,int kind)
        {
            if (p<0 || p>b.Length-8 || Int(b,p)!=kind) return -1;
            int n=Int(b,p+4);
            return n>=8 && n%4==0 && n<=b.Length-p ? p+n : -1;
        }

        // Match complete comments only, never split an EMF+ record.
        static int Comment(byte[] b,int p,params int[] types)
        {
            int end=Next(b,p,70);
            if (end<0 || end-p<16 || Int(b,p+8)!=end-p-12 || Int(b,p+12)!=0x2B464D45) return -1;
            int q=p+16;
            foreach (int type in types)
            {
                if (end-q<12 || BitConverter.ToUInt16(b,q)!=type) return -1;
                int n=Int(b,q+4);
                if (n<12 || n%4!=0 || n>end-q || Int(b,q+8)!=n-12) return -1;
                q+=n;
            }
            return q==end ? end : -1;
        }

        const int Object=0x4008, Lines=0x400D, Polygon=0x400C, GetDC=0x4004;
        static int AppendGroup(byte[] b,int start,MemoryStream batch)
        {
            int lineEnd=Comment(b,start,Object,Lines);
            int p=Next(b,lineEnd,33); // SaveDC around the legacy fallback
            if (p<0) return -1;
            while (p<=b.Length-8 && Int(b,p)!=34)
            {
                int kind=Int(b,p);
                if (kind==70 || kind==33 || kind==14) return -1;
                p=Next(b,p,kind);
                if (p<0) return -1;
            }
            int end=Next(b,p,34);
            if (end-p!=12 || Int(b,p+8)!=-1) return -1;
            // Only eliminate a balanced select/deselect/delete with no
            // GDI painting between the two EMF+ operations.
            int move=Comment(b,end,GetDC);
            int brush=Next(b,move,27),select=Next(b,brush,39),poly=Next(b,select,37);
            if (poly<0 || select-brush!=24 || poly-select!=12 || Int(b,brush+8)!=Int(b,select+8)) return -1;
            int outline=Comment(b,poly,Polygon);
            int done=Comment(b,outline,Object,Lines);
            int reset=Comment(b,done,GetDC),del=Next(b,reset,37),last=Next(b,del,40);
            int next=Next(b,last,27);
            if (next<0 || del-reset!=12 || last-del!=12 || Int(b,reset+8)!=unchecked((int)0x80000005) ||
                Int(b,del+8)!=Int(b,brush+8) || Comment(b,next,Object,Lines)<0) return -1;
            batch.Write(b,start+16,lineEnd-start-16);
            batch.Write(b,poly+16,outline-poly-16);
            batch.Write(b,outline+16,done-outline-16);
            return next;
        }

        internal static byte[] Compact(string path,Gdi.Imaging.Metafile image,CancellationToken token)
        {
            if (!image.GetMetafileHeader().IsEmfPlusDual()) return null;
            byte[] b;
            using (var r=new BinaryReader(File.OpenRead(path)))
            {
                long size=r.BaseStream.Length;
                if (size<88 || size>96L*1024*1024) return null;
                r.BaseStream.Position=48;
                if (r.ReadUInt32()!=size || r.ReadUInt32()<10000) return null;
                r.BaseStream.Position=0;
                b=r.ReadBytes((int)size);
                if (b.Length!=size) return null;
            }
            using (var output=new MemoryStream())
            using (var batch=new MemoryStream())
            using (var writer=new BinaryWriter(output))
            {
                int p=0,records=0,groups=0;
                while (p<=b.Length-8)
                {
                    if ((records&511)==0) token.ThrowIfCancellationRequested();
                    int kind=Int(b,p);
                    int end=Next(b,p,kind);
                    if (end<0) return null;
                    if (kind==70)
                    {
                        batch.SetLength(0);
                        while (batch.Length<12000)
                        {
                            int next=AppendGroup(b,p,batch);
                            if (next<0) break;
                            p=next;groups++;
                        }
                        if (batch.Length!=0)
                        {
                            writer.Write(70);writer.Write((int)batch.Length+16);
                            writer.Write((int)batch.Length+4);writer.Write(0x2B464D45);
                            writer.Write(batch.GetBuffer(),0,(int)batch.Length);
                            records++;
                            continue;
                        }
                    }
                    writer.Write(b,p,end-p);records++;p=end;
                }
                if (p!=b.Length || groups<128 || output.Length<88) return null;
                output.Position=48;writer.Write((int)output.Length);writer.Write(records);
                return output.ToArray();
            }
        }
    }
}
