using System;
using System.Drawing;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class DesktopScreenshotRegionWindow : Form {
    readonly Bitmap original;
    Bitmap translated;
    readonly PictureBox image;
    readonly Button toggle;
    readonly string originalLabel,translatedLabel;
    readonly ToolTip tips=new ToolTip();
    internal Func<string,bool,string> Submit;
    internal Action Retry,Favorite,SaveImages;
    readonly VrCaptureResult data;
    readonly float px;
    VrCapturePaintReport report;
    int offset;
    readonly Rectangle reserved;
    readonly Button copy,send;
    readonly Control[] owned;
    internal string CurrentText {get{return image.Image==original?data.Original:data.Translation;}}
    void Perform(Button button,bool sending) {
        if(Submit==null||String.IsNullOrWhiteSpace(CurrentText)) return;
        string feedback=Submit(CurrentText,sending);
        if(Visible&&!IsDisposed) tips.Show(feedback,button,0,button.Height,1700);
    }
    internal void ScrollBy(int delta) {
        if(image.Image==original||report.ScrollRange==0) return;
        int next=Math.Max(0,Math.Min(report.ScrollRange,offset+delta));
        if(next==offset) return;
        var old=translated;
        translated=VrCaptureArtwork.Readable(data,original,image.Size,px,next,out report,reserved);
        image.Image=translated;offset=next;old.Dispose();
    }

    internal DesktopScreenshotRegionWindow(VrCaptureResult result,InterfaceText ui,Rectangle selection,bool history=false,string notice=null,bool failed=false) {
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;
        TopMost=true;
        Text=ui.Get("vrCaptureResult");

        data=result;
        Location=selection.Location;
        using(var g=CreateGraphics()) px=16*g.DpiX/96f;
        original=VrCaptureArtwork.Open(result.Png);
        originalLabel=ui.Get("captureOriginalShort");
        translatedLabel=ui.Get("captureTranslatedShort");
        toggle=new PairWindow.IconButton(""){TextOnly=true,Text=originalLabel};
        toggle.Click+=(s,e)=>ToggleImage();
        toggle.AutoSize=false;
        toggle.Size=new Size(Math.Max(TextRenderer.MeasureText(originalLabel,toggle.Font).Width,
            TextRenderer.MeasureText(translatedLabel,toggle.Font).Width)+24,32);
        copy=new PairWindow.IconButton("copy"){AccessibleName=ui.Get("captureCopyText")};
        send=new PairWindow.IconButton("send"){AccessibleName=ui.Get("chatboxSendShort")};
        copy.Click+=(s,e)=>Perform(copy,false);
        send.Click+=(s,e)=>Perform(send,true);
        var save=new PairWindow.IconButton("shotSave"){AccessibleName=ui.Get("captureSaveImages")};
        save.Click+=(s,e)=>{if(SaveImages!=null)SaveImages();};
        var star=new PairWindow.IconButton("shotFavorite"){AccessibleName=ui.Get("captureFavorite")};
        star.Click+=(s,e)=>{if(Favorite!=null)Favorite();};
        var retry=new PairWindow.IconButton(""){TextOnly=true,Text=ui.Get("translateRetry")};
        retry.Click+=(s,e)=>{if(Retry!=null)Retry();};
        retry.AutoSize=false;retry.Width=TextRenderer.MeasureText(retry.Text,retry.Font).Width+20;
        var close=new PairWindow.IconButton("clear");
        close.Click+=(s,e)=>Close();
        close.AutoSize=false;
        close.Size=new Size(36,32);
        close.AccessibleName=ui.Get("cancel");

        var toolbar=new Panel {BackColor=Style.Panel};
        int x=4;
        var controls=notice!=null?(failed?new Control[]{retry,close}:new Control[]{close}):
            history?new Control[]{star,save,toggle,copy,send,close}:new Control[]{toggle,copy,send,close};
        owned=new Control[]{toggle,star,save,retry,copy,send};
        if(notice!=null&&!String.IsNullOrWhiteSpace(result.Original)) {
            controls=failed?new Control[]{retry,copy,send,close}:new Control[]{copy,send,close};
            tips.SetToolTip(copy,notice+" · "+copy.AccessibleName);
            tips.SetToolTip(send,notice+" · "+send.AccessibleName);
        }
        int h=(int)(px*2.2);
        foreach(var button in controls) {
            button.Dock=DockStyle.None;button.AutoSize=false;
            button.Size=new Size(button==retry||button==toggle?button.Width:h+4,h);
            if(button.AccessibleName!=null) tips.SetToolTip(button,button.AccessibleName);
            button.Location=new Point(x,4);
            toolbar.Controls.Add(button);
            x+=button.Width+4;
        }
        var bar=ToolbarBounds(selection,new Size(x,h+8),Screen.FromRectangle(selection).WorkingArea);
        if(selection.IntersectsWith(bar)&&selection.Height>bar.Height+px*3) {
            reserved=bar;reserved.Offset(-selection.Left,-selection.Top);
        }
        try {
            if(notice==null) translated=VrCaptureArtwork.Readable(result,original,selection.Size,px,0,out report,reserved);
            else {translated=original;report=new VrCapturePaintReport(result);}
        } catch {original.Dispose();throw;}
        Bounds=Rectangle.Union(selection,bar);
        var imageArea=new Rectangle(selection.X-Left,selection.Y-Top,selection.Width,selection.Height);
        toolbar.Bounds=new Rectangle(bar.X-Left,bar.Y-Top,bar.Width,bar.Height);
        var windowRegion=new Region(imageArea);
        var mask=new Region();
        mask.MakeEmpty();
        foreach(var button in controls) {
            using(var path=MotionCard.Rounded(button.Bounds,8))mask.Union(path);
        }
        toolbar.Region=mask;
        using(var screenMask=mask.Clone()){
            screenMask.Translate(toolbar.Left,toolbar.Top);
            windowRegion.Union(screenMask);
        }
        Region=windowRegion;
        image=new PictureBox {Bounds=imageArea,Image=translated,SizeMode=PictureBoxSizeMode.StretchImage};
        toggle.AccessibleName=toggle.Text;
        if(notice!=null&&String.IsNullOrWhiteSpace(result.Original)) {
            var label=new Label {Dock=DockStyle.Fill,Text=notice,TextAlign=ContentAlignment.MiddleCenter,
                AutoEllipsis=false,BackColor=Style.Panel,ForeColor=Style.Text};
            image.Controls.Add(label);tips.SetToolTip(label,notice);
        }
        MouseWheel+=(s,e)=>ScrollBy(-Math.Sign(e.Delta)*Math.Max(1,Math.Min((int)(px*2),selection.Height/2)));
        int y=0;
        image.MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left){y=e.Y;image.Capture=true;}};
        image.MouseMove+=(s,e)=>{if(image.Capture&&e.Button==MouseButtons.Left){ScrollBy(y-e.Y);y=e.Y;}};
        image.MouseUp+=(s,e)=>image.Capture=false;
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
        if(keys==Keys.Down||keys==Keys.Up) {ScrollBy((keys==Keys.Down?1:-1)*(int)px);return true;}
        if(keys==Keys.Escape) {Close();return true;}
        return base.ProcessCmdKey(ref message,keys);
    }

    protected override void Dispose(bool disposing) {
        if(disposing) {
            var shape=Region;
            Region=null;
            if(shape!=null) shape.Dispose();
            tips.Dispose();
            if(owned!=null) foreach(var control in owned)if(control.Parent==null&&!control.IsDisposed)control.Dispose();
            if(image!=null) image.Image=null;
            if(original!=null) original.Dispose();
            if(translated!=null&&translated!=original) translated.Dispose();
        }
        base.Dispose(disposing);
    }
}
}
