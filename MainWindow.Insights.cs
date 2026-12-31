using System.Windows;
using System.Windows.Media.Media3D;
using System.Windows.Media;
using System.Windows.Controls;
using Color = System.Windows.Media.Color;
using Colors = System.Windows.Media.Colors;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;

namespace NothingBuds;
public partial class MainWindow
{
    private void InitInsights()
    {
        _devices.LinkLost += d => Dispatcher.BeginInvoke(() =>
        {
            if (d.BaseModel != "B185") return;
            Pref.Drops.Insert(0, DateTime.Now.ToString("MM/dd HH:mm"));
            Pref.Drops = Pref.Drops.Take(20).ToList(); Pref.Save();
        });
        LabInsights.IsVisibleChanged += (_, _) => { if (LabInsights.IsVisible) { DrawHeat(); UpdateInsights(); } };
        Buds3D.Camera = new PerspectiveCamera(new(0, 0, 7.6), new(0, 0, -1), new(0, 1, 0), 42);
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(68, 68, 72)));
        scene.Children.Add(new DirectionalLight(Colors.White, new(1, -2, -2)));
        scene.Children.Add(new DirectionalLight(Colors.Gray, new(-1, 1, 1)));
        var rotation = new AxisAngleRotation3D(new(0, 1, 0), -20);
        var model = new Model3DGroup { Transform = new RotateTransform3D(new AxisAngleRotation3D(new(1, 0, 0), 12)) };
        scene.Children.Add(model);
        var buds = new Model3DGroup { Transform = new RotateTransform3D(rotation) };
        model.Children.Add(buds);
        var mesh = new MeshGeometry3D();
        for (int a = 0; a <= 24; a++)
            for (int b = 0; b <= 40; b++)
            {
                double u = a * Math.PI / 24, v = b * Math.PI / 20;
                mesh.Positions.Add(new(Math.Sin(u) * Math.Cos(v), Math.Cos(u), Math.Sin(u) * Math.Sin(v)));
                if (a == 0 || b == 0) continue;
                int i = a * 41 + b;
                foreach (int j in new[] { i - 42, i - 41, i, i - 42, i, i - 1 }) mesh.TriangleIndices.Add(j);
            }
        mesh.Freeze();
        void Part(double x, double y, double z, double w, double h, double depth, Color color)
        {
            var mat = new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            mat.Children.Add(new SpecularMaterial(Brushes.LightGray, 55));
            var transform = new Transform3DGroup();
            transform.Children.Add(new ScaleTransform3D(w, h, depth));
            transform.Children.Add(new TranslateTransform3D(x, y, z));
            buds.Children.Add(new GeometryModel3D(mesh, mat) { Transform = transform });
        }
        foreach (int side in new[] { 1, -1 })
        {
            Part(side * .89, .34, 0, .49, .44, .51, Colors.WhiteSmoke);
            Part(side * .45, .23, -.12, .28, .29, .30, Colors.LightGray);
            Part(side * .225, .23, -.12, .06, .13, .14, Colors.Black);
            Part(side * 1.09, -.21, .25, .22, .79, .24, Colors.Gainsboro);
            Part(side * 1.1, .43, .47, .075, .045, .032, Colors.Black);
            Part(side * 1.09, -.69, .44, .033, .033, .022, side > 0 ? Colors.Red : Colors.Black);
        }
        Buds3D.Children.Add(new ModelVisual3D { Content = scene });
        Point anchor = default;
        Buds3D.MouseLeftButtonDown += (_, e) => { anchor = e.GetPosition(Buds3D); Buds3D.CaptureMouse(); };
        Buds3D.MouseMove += (_, e) =>
        {
            if (!Buds3D.IsMouseCaptured) return;
            var pos = e.GetPosition(Buds3D); rotation.Angle += pos.X - anchor.X; anchor = pos;
        };
        Buds3D.MouseLeftButtonUp += (_, _) => Buds3D.ReleaseMouseCapture();
    }
    private void DrawHeat()
    {
        Heat.Children.Clear();
        var days = TheApp.Usage.Snapshot().Days;
        for (int row = 0; row < 7; row++)
            for (int col = 0; col < 12; col++)
            {
                var day = DateTime.Today.AddDays(col * 7 + row - 83);
                double hrs = (days.FirstOrDefault(d => d.Date == day.ToString("yyyy-MM-dd"))?.ListenSec ?? 0) / 3600;
                Heat.Children.Add(new Border
                {
                    Background = hrs == 0 ? Brushes.Gray : Brushes.OrangeRed,
                    Opacity = hrs == 0 ? .18 : Math.Min(1, .32 + hrs * .17),
                    ToolTip = $"{day:MMM dd}   {hrs:F1} h",
                    Margin = new Thickness(2),
                    CornerRadius = new CornerRadius(3)
                });
            }
    }
    private void UpdateInsights()
    {
        if (!LabInsights.IsVisible) return;
        if (_seconds % 60 == 0) DrawHeat();
        static string Pct(int? amount) => amount is int percent ? $"{percent}%" : "--";
        Battery3D.Text = Pair is { } d ? $"L  {Pct(d.BatteryLeft)}                 R  {Pct(d.BatteryRight)}" : "Offline";
        SignalScan.Content = TheApp.Radar.Running ? "Stop scan" : "Scan signal";
        SignalLabel.Text = TheApp.Radar.Running ? RadarText.Text + "  " + RadarSub.Text : "Bluetooth";
        DropLog.Text = Pref.Drops.Count == 0 ? "No recorded drops" : "Recent drops   " + string.Join("   ", Pref.Drops.Take(5));
    }
}
