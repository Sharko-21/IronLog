using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
namespace IronLog.Desktop;

internal sealed record PointValue(string Day,double? Value,double? Target=null);
internal sealed class TrendChart : FrameworkElement
{
    List<PointValue> points=[];int hover=-1;
    public string Unit {get;set;}="";
    public void Set(List<PointValue> p){points=p;hover=-1;InvalidateVisual();}
    public TrendChart()
    {
        MinHeight=100;Focusable=true;MouseMove+=(_,e)=>{if(points.Count==0)return;
            hover=Math.Clamp((int)Math.Round((e.GetPosition(this).X-49)/Math.Max(1,ActualWidth-65)*(points.Count-1)),0,points.Count-1);
            var p=points[hover];ToolTip=Ui.Date(p.Day)+"   "+Ui.F(p.Value)+" "+Unit+(p.Target==null?"":"   План "+Ui.F(p.Target));InvalidateVisual();};
        MouseLeave+=(_,_)=>{hover=-1;InvalidateVisual();};
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);var muted=Ui.Brush("Muted");var accent=Ui.Brush("Accent");var edge=new Pen(Ui.Brush("Edge"),1);
        double w=ActualWidth,h=ActualHeight;if(w<80 || h<60)return;
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,w,h));
        void Label(string t,double x,double y,Brush brush,double size=11)
        {dc.DrawText(new FormattedText(t,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip),new(x,y));}
        var vals=points.SelectMany(p=>new[]{p.Value,p.Target}).OfType<double>().ToList();
        if(vals.Count==0){Label("Нет значений за выбранный период",12,h*.43,muted,13);return;}
        double top=9,bottom=h-23,left=47,right=w-12,max=Math.Max(1,vals.Max());
        double magnitude=Math.Pow(10,Math.Floor(Math.Log10(max/3)));
        double tick=new[]{1d,2d,5d,10d}.Select(x=>x*magnitude).First(x=>x>=max/3);
        if(Unit is "подходов" or "подх." or "повт." or "рек." or "трен.")tick=Math.Max(1,tick);
        max=Math.Ceiling(max/tick)*tick;
        double X(int i)=>points.Count==1?(left+right)/2:left+(right-left)*i/(points.Count-1);
        double Y(double v)=>bottom-(bottom-top)*v/max;
        for(double v=0;v<=max+tick/1000;v+=tick){dc.DrawLine(edge,new(left,Y(v)),new(right,Y(v)));Label(v>=10000?(v/1000).ToString("0.#")+"к":v.ToString("0.#"),1,Y(v)-7,muted);}
        void Series(Func<PointValue,double?> get,Brush br,bool dashed)
        {
            var pen=new Pen(br,2){DashStyle=dashed?DashStyles.Dash:DashStyles.Solid,LineJoin=PenLineJoin.Round};
            var geometry=new StreamGeometry();bool any=false,previous=false;
            using(var g=geometry.Open())
            {for(int i=0;i<points.Count;i++){if(get(points[i]) is not double val){previous=false;continue;}
                var at=new Point(X(i),Y(val));if(!previous)g.BeginFigure(at,false,false);else g.LineTo(at,true,false);
                if(points.Count<=35 || i==hover)dc.DrawEllipse(br,null,at,2.4,2.4);previous=true;any=true;}}
            if(any)dc.DrawGeometry(null,pen,geometry);
        }
        if(points.Any(p=>p.Target!=null))Series(p=>p.Target,muted,true);
        Series(p=>p.Value,accent,false);
        Label(Ui.Date(points[0].Day),left,bottom+4,muted);
        if(points.Count>1)Label(Ui.Date(points[^1].Day),Math.Max(left+75,right-65),bottom+4,muted);
        if(hover>=0){double x=X(hover);dc.DrawLine(new Pen(muted,1){DashStyle=DashStyles.Dot},new(x,top),new(x,bottom));
            if(points[hover].Value is double v)dc.DrawEllipse(accent,null,new(x,Y(v)),4,4);}
    }
}
