using System;
using System.Drawing;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class DesktopScreenshotRegionWindow : Form {
    readonly Bitmap original,translated;
    readonly PictureBox image;
    readonly Button toggle;
    readonly string originalLabel,translatedLabel;
    readonly ToolTip tips=new ToolTip();
    internal Action ShowDetails;

    internal DesktopScreenshotRegionWindow(VrCaptureResult result,InterfaceText ui,Rectangle selection) {
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;
        TopMost=true;
        Text=ui.Get("vrCaptureResult");

        original=VrCaptureArtwork.Open(result.Png);
        VrCapturePaintReport report;
        try {
            translated=VrCaptureArtwork.RenderRegions(result,original,false,Math.Max(original.Width,original.Height),out report);
        } catch {original.Dispose();throw;}

        originalLabel=ui.Get("captureOriginalShort");
        translatedLabel=ui.Get("captureTranslatedShort");
        toggle=Style.Button(originalLabel,ToggleImage);
        toggle.AutoSize=false;
        toggle.Size=new Size(Math.Max(TextRenderer.MeasureText(originalLabel,toggle.Font).Width,
            TextRenderer.MeasureText(translatedLabel,toggle.Font).Width)+24,32);
        var details=new PairWindow.IconButton("shotText") {Size=new Size(36,32),AccessibleName=ui.Get("captureText")};
        details.Click+=(s,e)=>{if(ShowDetails!=null) ShowDetails();};
        tips.SetToolTip(details,report.Complete?details.AccessibleName:VrPanel.CaptureCoverageCaption(ui,report));
        var close=Style.Button("×",Close);
        close.AutoSize=false;
        close.Size=new Size(36,32);
        close.AccessibleName=ui.Get("cancel");

        var toolbar=new Panel {BackColor=Style.Panel};
        int x=4;
        foreach(var button in new Control[]{toggle,details,close}) {
            button.Location=new Point(x,4);
            toolbar.Controls.Add(button);
            x+=button.Width+4;
        }
        var bar=ToolbarBounds(selection,new Size(x,40),Screen.FromRectangle(selection).WorkingArea);
        Bounds=Rectangle.Union(selection,bar);
        var imageArea=new Rectangle(selection.X-Left,selection.Y-Top,selection.Width,selection.Height);
        toolbar.Bounds=new Rectangle(bar.X-Left,bar.Y-Top,bar.Width,bar.Height);
        var windowRegion=new Region(imageArea);
        windowRegion.Union(toolbar.Bounds);
        Region=windowRegion;
        image=new PictureBox {Bounds=imageArea,Image=translated,SizeMode=PictureBoxSizeMode.Normal};
        Controls.Add(image);
        Controls.Add(toolbar);
        toolbar.BringToFront();
    }

    internal static Rectangle ToolbarBounds(Rectangle selection,Size size,Rectangle work) {
        int x=Math.Max(work.Left,Math.Min(selection.Right-size.Width,work.Right-size.Width));
        int y=selection.Top-size.Height-4;
        if(y<work.Top) y=selection.Bottom+4;
        if(y+size.Height>work.Bottom) y=Math.Max(work.Top,selection.Top);
        return new Rectangle(x,y,size.Width,size.Height);
    }

    void ToggleImage() {
        image.Image=image.Image==original?translated:original;
        toggle.AccessibleName=toggle.Text=image.Image==original?translatedLabel:originalLabel;
    }

    protected override bool ProcessCmdKey(ref Message message,Keys keys) {
        if(keys==Keys.Escape) {Close();return true;}
        return base.ProcessCmdKey(ref message,keys);
    }

    protected override void Dispose(bool disposing) {
        if(disposing) {
            var shape=Region;
            Region=null;
            if(shape!=null) shape.Dispose();
            tips.Dispose();
            if(image!=null) image.Image=null;
            if(original!=null) original.Dispose();
            if(translated!=null) translated.Dispose();
        }
        base.Dispose(disposing);
    }
}
}
