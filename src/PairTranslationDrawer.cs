using System;
using System.Drawing;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly MotionTween translationDrawerMotion=new MotionTween();
    MotionCard translationDrawer;
    ThemeSwitch drawerAutoTranslate,drawerAutoCopy,drawerOutboundOnly,drawerRomaji;
    DrawerDismissFilter translationDrawerFilter;

    void RefreshTranslationOptionsButton() {
        var title=ui.Get("translationOptionsShort");
        translationOptionsButton.SetCaption(title,"");
        Tooltip(translationOptionsButton,title);
    }
    void ToggleTranslationDrawer() {
        if(translationDrawer!=null) {CloseTranslationDrawer();return;}
        CloseToolsDrawer();
        var drawer=new MotionCard {BackColor=Style.Panel,Padding=new Padding(13,10,13,10),Visible=false};
        var grid=new PaintLayout {Dock=DockStyle.Fill,Margin=Padding.Empty,ColumnCount=1,RowCount=4,
            BackColor=Style.Panel};
        for(int row=0;row<4;row++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute,DrawerRowHeight()));
        drawerAutoTranslate=DrawerSwitch("autoTranslate",ToggleAutomaticTranslation);
        drawerAutoCopy=DrawerSwitch("automaticCopy",ToggleQuickCopy);
        drawerOutboundOnly=DrawerSwitch("copyOutboundOnly",ToggleDrawerCopyDirection);
        grid.Controls.Add(drawerAutoTranslate,0,0);
        grid.Controls.Add(drawerAutoCopy,0,1);
        grid.Controls.Add(drawerOutboundOnly,0,2);
        drawerRomaji=DrawerSwitch("vrAutoRomajiTip",ToggleRomajiCopy);
        grid.Controls.Add(drawerRomaji,0,3);
        drawer.Controls.Add(grid);
        translationDrawer=drawer;
        Controls.Add(drawer);
        drawer.BringToFront();
        translationDrawerFilter=new DrawerDismissFilter(this);
        Application.AddMessageFilter(translationDrawerFilter);
        translationOptionsButton.SetIcon("optionsDown");
        translationOptionsButton.AccessibleDescription=ui.Get("translationOptionsOpened");
        RefreshTranslationDrawerState();
        translationDrawerMotion.Run(0,1,230,value=>{
            if(translationDrawer!=drawer) return;
            var bounds=TranslationDrawerBounds();bounds.Y+=(int)Math.Round(8*(1-value));
            drawer.Bounds=bounds;
        });
        drawer.Visible=true;
        drawerAutoTranslate.Focus();
    }
    ThemeSwitch DrawerSwitch(string title,Action click) {
        var toggle=new ThemeSwitch {Dock=DockStyle.Fill,Name=title,Text=ui.Get(title),AutoCheck=false,Margin=Padding.Empty,
            ForeColor=Style.Text};
        toggle.Click+=(s,e)=>click();
        return toggle;
    }
    int DrawerRowHeight() {return Math.Max((int)Math.Round(37*DeviceDpi/96.0),Font.Height+12);}
    Rectangle TranslationDrawerBounds() {
        var anchor=RectangleToClient(translationOptionsButton.RectangleToScreen(translationOptionsButton.ClientRectangle));
        int desired=(int)Math.Round(320*DeviceDpi/96.0);
        var options=new[]{drawerAutoTranslate,drawerAutoCopy,drawerOutboundOnly,drawerRomaji};
        int count=!settings.AutoCopy?2:languages[0].Code=="ja"||languages[1].Code=="ja"?4:3;
        for(int i=0;i<count;i++)desired=Math.Max(desired,InterfaceCaption.Width(options[i].Text,options[i].Font)+74*DeviceDpi/96);
        int width=Math.Min(ClientSize.Width-16,desired);
        int height=translationDrawer.Padding.Vertical;
        var grid=(TableLayoutPanel)drawerAutoTranslate.Parent;
        for(int i=0;i<options.Length;i++) {
            int h=i>=count?0:Math.Max(DrawerRowHeight(),InterfaceCaption.WrappedHeight(options[i].Text,options[i].Font,
                Math.Max(30,width-translationDrawer.Padding.Horizontal-54*DeviceDpi/96))+10);
            if(grid.RowStyles[i].Height!=h)grid.RowStyles[i].Height=h;
            height+=h;
        }
        return new Rectangle(Math.Max(8,Math.Min(anchor.Right-width,ClientSize.Width-width-8)),
            Math.Max(8,anchor.Top-height-8),width,height);
    }
    void RefreshTranslationDrawerState() {
        drawerAutoTranslate.Checked=settings.TranslateAutomatically;
        drawerAutoCopy.Checked=settings.AutoCopy;
        drawerOutboundOnly.Checked=!settings.CopyBothDirections;
        drawerOutboundOnly.Visible=settings.AutoCopy;
        drawerRomaji.Visible=settings.AutoCopy&&(languages[0].Code=="ja"||languages[1].Code=="ja");
        drawerRomaji.Checked=settings.AutoCopyJapaneseRomaji;
        translationDrawer.Bounds=TranslationDrawerBounds();
    }
    void ToggleAutomaticTranslation() {
        var next=settings.Clone();
        next.TranslateAutomatically=!next.TranslateAutomatically;
        try {next.Save();settings=next;}
        catch {status.Text=ui.Get("saveFailed");return;}
        if(!settings.TranslateAutomatically) debounce.Stop();
        else if(source>=0&&!currentResult&&request==null) Queue();
        UpdateActions();
        if(!settings.TranslateAutomatically&&request==null) ShowIdle();
    }
    void ToggleDrawerCopyDirection() {
        var next=settings.Clone();
        next.AutoCopyBothDirections=!settings.CopyBothDirections;
        next.AutoCopyDirectionChosen=true;
        try {next.Save();settings=next;}
        catch {status.Text=ui.Get("saveFailed");return;}
        if(!CanCopyResultAutomatically()) romajiCopyTicket=-1;
        RefreshTranslationDrawerState();
    }
    void CloseTranslationDrawer(bool focus=false) {
        if(translationDrawer==null) return;
        var drawer=translationDrawer;
        translationDrawer=null;
        translationDrawerMotion.Stop();
        Application.RemoveMessageFilter(translationDrawerFilter);
        translationDrawerFilter=null;
        drawer.Dispose();
        drawerAutoTranslate=drawerAutoCopy=drawerOutboundOnly=drawerRomaji=null;
        translationOptionsButton.SetIcon("optionsUp");
        translationOptionsButton.AccessibleDescription="";
        if(focus&&translationOptionsButton.CanFocus) translationOptionsButton.Focus();
    }
    sealed class DrawerDismissFilter : IMessageFilter {
        readonly PairWindow owner;
        readonly bool recording;
        internal DrawerDismissFilter(PairWindow owner,bool recording=false) {this.owner=owner;this.recording=recording;}
        public bool PreFilterMessage(ref Message message) {
            var card=recording?owner.modes:owner.translationDrawer;
            var button=recording?owner.recordArrow:owner.translationOptionsButton;
            if(card==null)return false;
            if(message.Msg==0x100&&message.WParam.ToInt32()==(int)Keys.Escape) {
                if(recording){owner.CloseModes();button.Focus();}else owner.CloseTranslationDrawer(true);
                return true;
            }
            if(message.Msg==0x201||message.Msg==0x204||message.Msg==0x207||message.Msg==0xA1) {
                var point=Control.MousePosition;
                if(!card.RectangleToScreen(card.ClientRectangle).Contains(point)&&
                    !button.RectangleToScreen(button.ClientRectangle).Contains(point)){
                    if(recording)owner.CloseModes();else owner.CloseTranslationDrawer();
                }
            }
            return false;
        }
    }
}
}
