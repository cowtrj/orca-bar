using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

// The build embeds both official downloads unchanged. No installation assets
// or network access are needed at runtime.
internal static class AgentIcon
{
    static readonly BitmapSource Agy=LoadAgy();
    static readonly DrawingImage Blossom=LoadBlossom();

    static BitmapSource LoadAgy()
    {
        using (var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("Antigravity.png")) {
            var png=BitmapFrame.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            png.Freeze();
            return png;
        }
    }

    static DrawingImage LoadBlossom()
    {
        // The official black Blossom SVG contains a single filled path.
        var xml=new XmlDocument { XmlResolver=null };
        using (var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("OpenAI.svg"))
            xml.Load(input);
        var svg=xml.DocumentElement;
        var drawing=new DrawingGroup();
        using (var dc=drawing.Open()) {
            var viewport=Rect.Parse(svg.GetAttribute("viewBox"));
            dc.DrawRectangle(Brushes.Transparent,null,viewport);
            var path=(XmlElement)svg.GetElementsByTagName("path")[0];
            dc.DrawGeometry(Brushes.Black,null,Geometry.Parse(path.GetAttribute("d")));
        }
        var icon=new DrawingImage(drawing);
        icon.Freeze();
        return icon;
    }

    public static FrameworkElement Create(string agent, double size)
    {
        bool codex=agent=="codex";
        var image=new Image { Source=codex ? (ImageSource)Blossom : Agy, Stretch=Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        var tile=new Border { Width=size, Height=size, CornerRadius=new CornerRadius(size*0.26),
            Background=codex ? new SolidColorBrush(Color.FromRgb(223,220,215)) : Brushes.Transparent,
            Child=image, VerticalAlignment=VerticalAlignment.Center };
        AutomationProperties.SetName(image,codex ? "Codex" : "Antigravity");
        AutomationProperties.SetAutomationId(image,codex ? "IconCodex" : "IconAgy");
        return tile;
    }
}
