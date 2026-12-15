// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EpsReader
{
    // A render keeps its own snapshot. Never put a user path in the PostScript program.
    internal sealed class EpsFonts
    {
        public static volatile EpsFonts Current = new EpsFonts(new string[0]);
        readonly byte[][] data;
        public readonly string Key = Guid.NewGuid().ToString("N");
        public readonly int Mode; // 0 standard, 1 outline vector exports, 2 recover ink bounds
        internal readonly Dictionary<string, double[]> Bounds = new Dictionary<string, double[]>();
        public int Count { get { return data.Length; } }

        public EpsFonts(string[] files)
        {
            int remaining = 16 * 1024 * 1024;
            if (files.Length > 12) throw InvalidFont();
            data = new byte[files.Length][];
            for (int i = 0; i < files.Length; i++)
            {
                using (var reader = new BinaryReader(File.OpenRead(files[i])))
                {
                    long length = reader.BaseStream.Length;
                    if (length < 12 || length > remaining || reader.ReadUInt32() != 256) throw InvalidFont();
                    reader.BaseStream.Position = 0;
                    data[i] = reader.ReadBytes((int)length);
                    remaining -= (int)length;
                }
            }
        }

        static Exception InvalidFont()
        {
            return new InvalidDataException(Language.T("请选择标准 TTF 字体，最多 12 个，合计不超过 16 MiB。",
                "Select up to 12 TrueType fonts (.ttf), 16 MiB total."));
        }

        readonly Dictionary<string,string[]> approved = new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
        public bool HasAlternatives { get { return approved.Count != 0; } }
        EpsFonts(byte[][] bytes, int mode, Dictionary<string,string[]> names)
        {
            data = bytes; Mode = mode; approved = names;
        }
        public EpsFonts WithMode(int mode) { return new EpsFonts(data, mode, approved); }
        public EpsFonts WithAlternatives(string path, string[] names)
        {
            var next = new Dictionary<string,string[]>(approved,approved.Comparer);
            var valid = names.Where(n => Alternative(n) != null).Distinct().Take(12).ToArray();
            if (valid.Length == 0) next.Remove(path);
            else next[path] = valid;
            return new EpsFonts(data, Mode, next);
        }
        public string[] Alternatives(string path)
        {
            string[] names;
            return path != null && approved.TryGetValue(path,out names) ? names : new string[0];
        }
        // Only known Latin families. Custom encodings (Symbol, CM, STIX, MathType)
        // cannot safely be mapped to a text font by visual similarity.
        public static string Alternative(string name)
        {
            var match = Regex.Match(name, @"\A(DejaVuSansMono|DejaVuSans|DejaVuSerif|LiberationSans|LiberationSerif|LiberationMono|FreeSans|FreeSerif|FreeMono|Roboto|OpenSans|Calibri|Verdana|Georgia|Tahoma|Consolas)(?:-(Regular|Bold|Italic|Oblique|BoldItalic|BoldOblique))?\z");
            if (!match.Success) return null;
            string family = match.Groups[1].Value, style = match.Groups[2].Value;
            bool serif = family.EndsWith("Serif") || family == "Georgia";
            bool bold = style.Contains("Bold"), italic = style.Contains("Italic") || style.Contains("Oblique");
            string face = serif ? "Times" : family.EndsWith("Mono") || family == "Consolas" ? "Courier" : "Helvetica";
            if (!bold && !italic) return serif ? "Times-Roman" : face;
            return face + "-" + (bold ? "Bold" : "") + (italic ? (serif ? "Italic" : "Oblique") : "");
        }
        internal static string Prolog(string[] names)
        {
            var sb = new StringBuilder();
            foreach (string name in names)
            {
                string target = Alternative(name);
                if (target != null)
                    sb.AppendFormat("/{0} /{1} findfont dup length dict copy dup /FontName /{0} put definefont pop\n", name, target);
            }
            return sb.ToString();
        }

        // Compare name ID 6 (PostScript name). A family-name match can silently
        // change the weight, symbol encoding or metrics of a mathematical font.
        static int U16(BinaryReader r) { return (r.ReadByte() << 8) | r.ReadByte(); }
        static long U32(BinaryReader r) { return ((long)U16(r) << 16) | (uint)U16(r); }
        static string PostScriptName(BinaryReader r, long face)
        {
            var stream = r.BaseStream;
            stream.Position = face;
            if (U32(r) != 65536) return null;
            int tables = U16(r);
            if (tables > 256) return null;
            long names = 0, end = 0, os2 = 0;
            stream.Position = face + 12;
            for (int i = 0; i < tables; i++)
            {
                string tag = Encoding.ASCII.GetString(r.ReadBytes(4));
                stream.Position += 4;
                long pos = U32(r), size = U32(r);
                if (pos + size > stream.Length) return null;
                if (tag == "name") { names = pos; end = pos + size; }
                if (tag == "OS/2" && size >= 10) os2 = pos;
            }
            if (names == 0 || os2 == 0) return null;
            stream.Position = os2 + 8;
            if ((U16(r) & 0x302) != 0) return null;
            stream.Position = names + 2;
            int count = U16(r);
            long strings = names + U16(r);
            if (count > 4096 || strings > end || stream.Position + 12L * count > end) return null;
            for (int j = 0; j < count; j++)
            {
                int platform = U16(r);
                stream.Position += 4;
                int id = U16(r), length = U16(r);
                long start = strings + U16(r);
                if (id != 6 || (platform != 0 && platform != 3) || length > 200 || start + length > end) continue;
                stream.Position = start;
                return Encoding.BigEndianUnicode.GetString(r.ReadBytes(length));
            }
            return null;
        }

        static void Put(byte[] bytes, int offset, uint n)
        {
            for (int i = 3; i >= 0; i--) { bytes[offset+i] = (byte)n; n >>= 8; }
        }
        // A TTC uses absolute table offsets. Repack just the requested face,
        // align shared tables to 4 bytes and rebuild head.checkSumAdjustment.
        static byte[] SingleFace(BinaryReader r, long face, int budget)
        {
            r.BaseStream.Position = face + 4;
            int count = U16(r), size = 12 + count * 16, head = -1;
            if (size > budget) return null;
            int[] offsets = new int[count], lengths = new int[count];
            for (int i = 0; i < count; i++)
            {
                r.BaseStream.Position = face + 12 + i*16;
                bool header = U32(r) == 0x68656164;
                r.BaseStream.Position += 4;
                long start = U32(r), length = U32(r);
                if (length > budget - size || start+length > r.BaseStream.Length) return null;
                if (header && length >= 12) head = size;
                offsets[i] = (int)start; lengths[i] = (int)length;
                size += (lengths[i]+3)&~3;
            }
            if (head < 0 || size > budget) return null;
            var bytes = new byte[size];
            int at = 12 + count * 16;
            r.BaseStream.Position = face;
            if (r.Read(bytes,0,at) != at) return null;
            for (int i = 0; i < count; i++)
            {
                Put(bytes,20+16*i,(uint)at);
                r.BaseStream.Position = offsets[i];
                if (r.Read(bytes,at,lengths[i]) != lengths[i]) return null;
                at += (lengths[i]+3)&~3;
            }
            Put(bytes,head+8,0);
            uint sum = 0;
            for (int i = 0; i < size; i+=4)
                sum = unchecked(sum+(uint)(bytes[i]<<24 | bytes[i+1]<<16 | bytes[i+2]<<8 | bytes[i+3]));
            Put(bytes,head+8,unchecked(0xB1B0AFBAu-sum));
            return bytes;
        }

        public EpsFonts Match(string[] missing)
        {
            var need = new HashSet<string>(missing, StringComparer.Ordinal);
            var found = new List<byte[]>(data);
            int free = 16 * 1024 * 1024 - data.Sum(f => f.Length);
            foreach (string dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts") })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string path in Directory.EnumerateFiles(dir, "*.ttf").Concat(Directory.EnumerateFiles(dir, "*.ttc")))
                {
                    if (found.Count >= 12 || need.Count == 0) break;
                    try
                    {
                        using (var r = new BinaryReader(File.OpenRead(path)))
                        {
                            bool collection = U32(r) == 0x74746366;
                            if (r.BaseStream.Length > (collection ? 128*1024*1024 : free)) continue;
                            r.BaseStream.Position = 8;
                            long faces = collection ? U32(r) : 1;
                            if (faces > 128) continue;
                            for (int i=0; i<faces && found.Count<12 && need.Count>0; i++)
                            {
                                r.BaseStream.Position = 12+i*4;
                                long face = collection ? U32(r) : 0;
                                string name = PostScriptName(r,face);
                                if (name == null || !need.Contains(name)) continue;
                                r.BaseStream.Position = 0;
                                var bytes = collection ? SingleFace(r,face,free) : r.ReadBytes((int)r.BaseStream.Length);
                                if (bytes == null) continue;
                                need.Remove(name);
                                if (found.Any(f => f.SequenceEqual(bytes))) continue;
                                found.Add(bytes); free -= bytes.Length;
                            }
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            if (found.Count == data.Length) return this;
            var next = new Dictionary<string,string[]>(approved.Comparer);
            foreach (var pair in approved)
            {
                var left = pair.Value.Where(n => !missing.Contains(n) || need.Contains(n)).ToArray();
                if (left.Length > 0) next[pair.Key] = left;
            }
            return new EpsFonts(found.ToArray(), Mode, next);
        }

        public void Stage(string folder)
        {
            if (Count == 0) return;
            string path = Path.Combine(folder, "fonts");
            Directory.CreateDirectory(path);
            for (int i = 0; i < Count; i++)
                File.WriteAllBytes(Path.Combine(path, i + ".ttf"), data[i]);
        }
    }
}
