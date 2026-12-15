// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace EpsReader
{
    internal sealed partial class QualityPane
    {
        Border auditLayer;
        Audit.Result result;
        Audit.Region focused;
        bool risks;
        int fontIndex;
        public string[] MissingNames { get { return report == null ? new string[0] : report.MissingNames; } }
        CancellationTokenSource batchJob;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string T(string zh,string en){ return Language.T(zh,en); }

        void InitAudit(Func<string[]> gallery, Action<Rect> center)
        {
            auditLayer=(Border)owner.FindName("AuditLayer");
            foreach(string key in new[]{"ColumnMm","LimitPt","LimitLine","LimitDpi"})
                Part<TextBox>(key).TextChanged+=delegate{ UpdateAudit(); };
            Part<Button>("SingleWidth").Click+=delegate{ Part<TextBox>("ColumnMm").Text="85"; };
            Part<Button>("DoubleWidth").Click+=delegate{ Part<TextBox>("ColumnMm").Text="180"; };
            Part<Button>("HighlightRisk").Click+=delegate{ risks=!risks; focused=null; UpdateAudit(); };
            Part<Button>("LocateSmall").Click+=delegate{
                if(result==null||result.First==null)return;
                focused=result.First; DrawAudit(); center(focused.Box);
            };
            Part<Button>("AuditCsv").Click+=delegate{ RunBatch(gallery()); };
            Part<Button>("LocateFont").Click+=delegate{
                if(report==null||report.Audit.Substituted.Count==0)return;
                var spans=report.Audit.Substituted;
                focused=spans[fontIndex];
                fontIndex=(fontIndex+1)%spans.Count;
                DrawAudit(); center(focused.Box);
            };
        }
        void ClearAudit()
        {
            risks=false; focused=null; result=null; auditLayer.Background=null;
            fontIndex=0;
            Part<Button>("HighlightRisk").Content=Language.Label("高亮风险");
        }
        double[] Limits()
        {
            var fields=new[]{"ColumnMm","LimitPt","LimitLine","LimitDpi"};
            double[] v=new double[4];
            for(int i=0;i<4;i++)
                if(!double.TryParse(Part<TextBox>(fields[i]).Text.Replace(',','.'),NumberStyles.AllowDecimalPoint,Inv,out v[i]))return null;
            return v[0]>=1 && v[0]<=5000 && v[1]<=200 && v[3]>=1 && v[3]<=2400?v:null;
        }
        void UpdateAudit()
        {
            if(report==null)return;
            var v=Limits();
            var a=report.Audit;
            Part<Button>("LocateFont").Visibility=a.Substituted.Count>0?Visibility.Visible:Visibility.Collapsed;
            var r=result=v==null?null:a.Assess(v[0],v[1],v[2],v[3]);
            Part<Button>("AuditCsv").IsEnabled=batchJob!=null||v!=null;
            Part<Button>("LocateSmall").IsEnabled=r!=null&&r.First!=null;
            Part<Button>("HighlightRisk").IsEnabled=r!=null;
            Part<Button>("HighlightRisk").Content=risks?T("取消高亮","Hide risks"):Language.Label("高亮风险");
            Part<TextBlock>("AuditResult").Text=r==null?T("请核对栏宽及阈值","Check width and limits"):
                T("最小字号 ","Smallest ")+Audit.Value(r.Size,a.EstimateText)+T(" · 红框 "," · Red ")+r.Small.Count+
                T("\n最细线宽 ","\nThinnest ")+Audit.Value(r.Stroke,a.EstimateLine)+T(" · 橙框 "," · Orange ")+r.Fine.Count+
                "\n"+(r.Density.HasValue?(r.Low?"⚠ ":"")+r.Density.Value.ToString("0")+" DPI":T("位图 DPI 未知或不适用","Raster DPI unknown or N/A"))+
                "\n"+(r.ReviewSize?T("字号估值接近阈值，请复核。","Font estimate near limit. "):"")+
                (a.Partial?T("仅部分区域。","Partial. "):"")+T("估算及未检出项请人工复核","Verify estimates and unknowns");
            DrawAudit();
        }
        static void Mark(DrawingContext dc,Audit.Region r,Color color)
        {
            var box=r.Box; box.Inflate(.002,.003);
            var pen=new Pen(new SolidColorBrush(color),.0018);
            color.A=32;
            dc.DrawRectangle(new SolidColorBrush(color),pen,box);
        }
        void DrawAudit()
        {
            auditLayer.Background=null;
            if(result==null||(!risks&&focused==null))return;
            var group=new DrawingGroup();
            using(var dc=group.Open())
            {
                if(risks)
                {
                    foreach(var r in result.Fine) Mark(dc,r,Colors.DarkOrange);
                    foreach(var r in result.Small) Mark(dc,r,Colors.Crimson);
                }
                if(focused!=null) Mark(dc,focused,Colors.DarkCyan);
            }
            var brush=new DrawingBrush(group){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,1,1),Stretch=Stretch.Fill};
            brush.Freeze(); auditLayer.Background=brush;
        }

        static string Csv(params object[] cells)
        {
            return string.Join(",",cells.Select(x=>{
                var s=Convert.ToString(x,Inv)??"";
                if(s.TrimStart().Length>0&&"=+@-".Contains(s.TrimStart()[0]))s="'"+s;
                return "\""+s.Replace("\"","\"\"")+"\"";
            }));
        }
        static string Method(double? value,bool estimated)
        { return !value.HasValue?"unknown":estimated?"estimate":"object"; }
        internal static string BatchRow(string path,double[] v,CancellationToken token)
        {
            var fileName=Path.GetFileName(path);
            try
            {
                var a=Quality.Inspect(path,token).Audit;
                var r=a.Assess(v[0],v[1],v[2],v[3]);
                return Csv(fileName,1,v[0],v[1],v[2],v[3],r.Size,Method(r.Size,a.EstimateText),
                    r.Stroke,Method(r.Stroke,a.EstimateLine),r.Density,r.Small.Count,r.Fine.Count,
                    r.Density.HasValue?(object)r.Low:null,a.Partial,"");
            }
            catch(OperationCanceledException){ throw; }
            catch(Exception ex){return Csv(fileName,1,v[0],v[1],v[2],v[3],"","","","","","","","","",ex.Message);}
        }
        async void RunBatch(string[] files)
        {
            if(batchJob!=null){ batchJob.Cancel(); return; }
            var v=Limits();
            if(v==null||files.Length==0)return;
            var dialog=new SaveFileDialog{Title=T("批量体检 · 各文件首页","Batch checks · first page")+" ("+files.Length+")",
                FileName="figure-audit.csv",DefaultExt=".csv",Filter="CSV|*.csv"};
            if(dialog.ShowDialog(floating??owner)!=true||!dialog.FileName.EndsWith(".csv",StringComparison.OrdinalIgnoreCase))return;
            var job=batchJob=new CancellationTokenSource();
            var button=Part<Button>("AuditCsv");
            try
            {
                var table=new StringBuilder("File,Page,Width_mm,Min_pt,Min_line_pt,Min_DPI,Smallest_pt,Text_method,Thinnest_pt,Line_method,Effective_DPI,Small_regions,Thin_regions,Low_DPI,Partial,Error\r\n");
                for(int i=0;i<files.Length;i++)
                {
                    button.Content=T("取消 ","Cancel ")+(i+1)+"/"+files.Length;
                    string path=files[i];
                    table.AppendLine(await Task.Run(()=>BatchRow(path,v,job.Token),job.Token));
                    job.Token.ThrowIfCancellationRequested();
                }
                File.WriteAllText(dialog.FileName,table.ToString(),new UTF8Encoding(true));
            }
            catch(OperationCanceledException){}
            catch(Exception ex){ if(!disposed)MessageBox.Show(floating??owner,ex.Message); }
            finally
            {
                batchJob=null; job.Dispose();
                button.Content=Language.Label("批量体检 CSV"); UpdateAudit();
            }
        }
    }
}
