using NothingBuds.Bluetooth;
using NothingBuds.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Globalization;
using Brushes=System.Windows.Media.Brushes;
using Color=System.Windows.Media.Color;
using Pen=System.Windows.Media.Pen;
using Point=System.Windows.Point;
using UserControl=System.Windows.Controls.UserControl;

namespace NothingBuds;

public sealed class BatteryGauge : FrameworkElement
{
    private int? _value;
    private bool _charging;
    public BatteryGauge(){Width=74;Height=32;}
    internal void Set(int? value,bool charging)
    {
        _value=value is >=0 and <=100?value:null;
        _charging=charging;
        var name=Tag switch {"L"=>"Left","R"=>"Right",_=>"Case"};
        var message=name+(_value.HasValue?$" {_value}%":" unavailable")+(charging?" · Charging":"");
        System.Windows.Automation.AutomationProperties.SetName(this,message);
        ToolTip=message;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        var center=new Point(15,16);
        var accent=AppSettings.Current.IslandSkin==3?Brushes.White:_charging?Brushes.LightGreen:_value<=15?Brushes.Tomato:Brushes.White;
        dc.DrawEllipse(null,new Pen(new SolidColorBrush(Color.FromArgb(62,255,255,255)),2),center,11,11);
        var stroke=new Pen(accent,2){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        if(_value==100)dc.DrawEllipse(null,stroke,center,11,11);
        else if(_value is >0)
        {
            double angle=_value.Value*Math.PI/50;
            var arc=new StreamGeometry();
            using(var g=arc.Open())
            {
                g.BeginFigure(new Point(15,5),false,false);
                g.ArcTo(new Point(15+11*Math.Sin(angle),16-11*Math.Cos(angle)),new Size(11,11),0,_value>50,SweepDirection.Clockwise,true,false);
            }
            dc.DrawGeometry(null,stroke,arc);
        }
        void Text(string text,double font,double x)
        {
            var shape=new FormattedText(text,CultureInfo.InvariantCulture,System.Windows.FlowDirection.LeftToRight,
                new Typeface((System.Windows.Media.FontFamily)FindResource("Inter"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal),
                font,Brushes.White,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(shape,new Point(x-shape.Width/2,16-shape.Height/2));
        }
        Text(Tag?.ToString()??"",10,15);
        Text(_value.HasValue?$"{_value}%":"--",13,50);
    }
}

public partial class WidgetStrip:UserControl
{
    private WidgetParts _parts;
    public WidgetStrip()=>InitializeComponent();
    internal double Configure(WidgetParts parts)
    {
        _parts=parts;
        double width=20;
        void Field(FrameworkElement element,WidgetParts flags,double size)
        {
            bool on=(parts&flags)!=0;
            element.Visibility=on?Visibility.Visible:Visibility.Collapsed;
            if(on)width+=size;
        }
        Field(Light,WidgetParts.Link,22);
        Field(LeftGauge,WidgetParts.Left,74);
        Field(RightGauge,WidgetParts.Right,74);
        Field(CaseGauge,WidgetParts.Case,74);
        Field(Mode,WidgetParts.Noise,105);
        Field(CompactVolume,WidgetParts.Volume,62);
        Field(CompactTrack,WidgetParts.Artist|WidgetParts.Track,154);
        Field(CompactClock,WidgetParts.Clock,54);
        Field(Meter,WidgetParts.Meter,42);
        return Math.Max(60,width);
    }
    internal void SetConnection(bool live)
    {
        Dot.Fill=live?AppSettings.Current.IslandSkin==3?Brushes.White:FloatingWindow.Res("RedBrush"):Brushes.Gray;
        Light.ToolTip=live?"Connected":"Disconnected";
    }
    internal void ShowBattery(EarDevice? d)
    {
        if(d?.Connected!=true)d=null;
        LeftGauge.Set(d?.BatteryLeft,d?.ChargingLeft==true);
        RightGauge.Set(d?.BatteryRight,d?.ChargingRight==true);
        CaseGauge.Set(d?.BatteryCase,d?.ChargingCase==true);
    }
    internal static string ModeLabel(EarDevice? d)=>d==null?"Not connected":!d.Connected?"Reconnecting":!d.Profile.HasAnc?d.Profile.MarketingName:d.Anc switch
    {
        AncMode.Transparency=>"Transparency",AncMode.Off=>"ANC off",_=>$"ANC {d.Anc}"
    };
    internal void SetTrack(MainWindow main)
    {
        var parts=new List<string>();
        if(_parts.HasFlag(WidgetParts.Track))parts.Add(main.NowTitle.Text);
        if(_parts.HasFlag(WidgetParts.Artist))parts.Add(main.NowArtist.Text);
        CompactTrack.Text=main.HasSession?string.Join(" · ",parts):"No playback";
        CompactTrack.ToolTip=CompactTrack.Text;
    }
    internal static void StylePill(Border pill,int skin)
    {
        pill.Background=skin switch
        {
            1=>new LinearGradientBrush(Color.FromArgb(225,69,74,87),Color.FromArgb(238,21,24,30),72),
            2=>new LinearGradientBrush(Color.FromRgb(91,13,19),Color.FromRgb(40,5,9),60),
            3=>new SolidColorBrush(Color.FromRgb(48,48,48)),
            _=>Brushes.Black
        };
        pill.BorderBrush=new SolidColorBrush(skin switch
        {
            1=>Color.FromRgb(126,132,146),2=>Color.FromRgb(182,56,60),
            3=>Color.FromRgb(112,112,112),_=>Color.FromRgb(60,60,60)
        });
    }
}

public partial class BudsWidget
{
    private TextBlock Mode=>Strip.Mode;
    private TextBlock CompactVolume=>Strip.CompactVolume;
    private TextBlock CompactClock=>Strip.CompactClock;
    private PulseMeter Meter=>Strip.Meter;
    private System.Windows.Shapes.Ellipse Wave=>Strip.Wave;
    private System.Windows.Shapes.Ellipse Dot=>Strip.Dot;
    private ScaleTransform WaveScale=>Strip.WaveScale;
    private void InitWidgetMenu()
    {
        var settings=AppSettings.Current;
        var menu=new System.Windows.Controls.ContextMenu{Background=Brushes.Black,Foreground=Brushes.White,BorderBrush=Brushes.DimGray,Padding=new Thickness(5)};
        MenuItem Add(string label,Action action)
        {
            var item=new MenuItem{Header=label,Padding=new Thickness(10,7,14,7)};
            item.Click+=(_,_)=>action();
            menu.Items.Add(item);return item;
        }
        Add("Customize widget",()=>{OpenRequested?.Invoke();_dashboard.OpenWidgetSettings();});
        var locked=Add("Lock position",()=>{settings.WidgetLocked=!settings.WidgetLocked;settings.Save();});
        var island=Add("Dynamic Island",()=>{settings.DynamicIsland=!settings.DynamicIsland;settings.Save();});
        Add("Hide widget",()=>{settings.Widget=false;settings.Save();});
        menu.Opened+=(_,_)=>{locked.IsChecked=settings.WidgetLocked;island.IsChecked=settings.DynamicIsland;};
        Pill.ContextMenu=menu;
        Grip.ToolTip="Drag to move · double-click to open · right-click for options · scroll for volume";
    }
}
