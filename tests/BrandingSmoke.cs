using System;
using System.Drawing;
using ApexCam;

class BrandingSmoke {
    static void Check(bool value,string message) { if(!value)throw new Exception(message); }
    static void Draw(Bitmap output,ObsScene scene) {
        using(var g=Graphics.FromImage(output)) {
            g.Clear(Color.Black);
            scene.RenderScene(g,output.Width,output.Height,true);
        }
    }
    static Bitmap RedFrame() {
        var image=new Bitmap(320,180);
        using(var g=Graphics.FromImage(image))g.Clear(Color.Red);
        return image;
    }
    static int Main() {
        using(var stream=typeof(MainForm).Assembly.GetManifestResourceStream("LensioBrand.noSignal"))
        using(var expected=new Bitmap(stream))
        using(var output=new Bitmap(1280,720))
        using(var first=new ObsLayer{Type=SourceType.Camera,X=450,Y=300,Width=480,Height=270,Visible=true,Opacity=1})
        using(var second=new ObsLayer{Type=SourceType.Camera,X=20,Y=20,Width=320,Height=180,Visible=true,Opacity=1})
        using(var overlay=new ObsLayer{Type=SourceType.ColorBox,X=1500,Y=800,Width=200,Height=130,Visible=true,Opacity=1,SolidColor=Color.Magenta}) {
            var scene=new ObsScene();
            Draw(output,scene);
            Check(output.GetPixel(640,360)==expected.GetPixel(640,360),"Empty scene did not show standby");
            scene.AddLayer(first);scene.AddLayer(second);scene.AddLayer(overlay);
            first.Rotation=22;first.CropLeft=.25f;first.Opacity=.4f;
            Draw(output,scene);
            foreach(var point in new[]{new Point(0,0),new Point(350,255),new Point(640,360),new Point(1279,719)})
                Check(output.GetPixel(point.X,point.Y)==expected.GetPixel(point.X,point.Y),"Offline camera geometry changed the scene background");
            Check(output.GetPixel(1050,560).ToArgb()==Color.Magenta.ToArgb(),"Standby covered an overlay");
            second.SetCameraFrame(RedFrame());
            Draw(output,scene);
            Check(output.GetPixel(50,50).ToArgb()==Color.Red.ToArgb(),"Live camera frame missing");
            Check(output.GetPixel(640,360).ToArgb()==Color.Black.ToArgb(),"Standby visible while another camera is live");
            second.SetCameraFrame(null);
            Draw(output,scene);
            Check(output.GetPixel(640,360)==expected.GetPixel(640,360),"Last disconnect did not restore standby");
        }
        Console.WriteLine("PASS fixed standby background, overlay ordering, live camera and disconnect");
        return 0;
    }
}
