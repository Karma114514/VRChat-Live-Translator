using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
// A page belongs to the current main window. Children return asynchronously, so
// opening a tool never creates a second message loop or interrupts the VR session.
internal class InlinePage : UserControl {
    internal event EventHandler Shown;
    internal Button AcceptButton,CancelButton;
    internal int PreferredWidth=680,PreferredHeight=360;
    internal bool FullPage;
    readonly TaskCompletionSource<DialogResult> result=new TaskCompletionSource<DialogResult>();
    internal Task<DialogResult> Outcome {get{return result.Task;}}
    internal Action<DialogResult> End;
    internal InlinePage() {
        AutoScaleMode=AutoScaleMode.Dpi;
        BackColor=Style.Background;ForeColor=Style.Text;DoubleBuffered=true;
        Margin=Padding.Empty;
    }
    internal void Ready(){if(Shown!=null)Shown(this,EventArgs.Empty);}
    internal Control Actions(Button apply,Button cancel) {
        var row=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
        apply.BackColor=DesktopTheme.Current.Primary;apply.ForeColor=DesktopTheme.Current.OnPrimary;
        apply.Dock=cancel.Dock=DockStyle.None;
        apply.Margin=cancel.Margin=Padding.Empty;
        row.Controls.AddRange(new Control[]{cancel,apply});
        row.SizeChanged+=(s,e)=>{
            int gap=8*row.DeviceDpi/96,space=Math.Max(1,(row.ClientSize.Width-gap-4)/2);
            int width=Math.Min(space,Math.Max(134*row.DeviceDpi/96,
                Math.Max(InterfaceCaption.Width(apply.Text,apply.Font),InterfaceCaption.Width(cancel.Text,cancel.Font))+2*gap));
            int h=Math.Min(41*row.DeviceDpi/96,Math.Max(1,row.ClientSize.Height-5));
            int right=row.ClientSize.Width-2;
            cancel.SetBounds(right-2*width-gap,(row.Height-h)/2,width,h);
            apply.SetBounds(right-width,(row.Height-h)/2,width,h);
        };
        AcceptButton=apply;CancelButton=cancel;
        return row;
    }
    internal Task<DialogResult> ShowInside(Control owner,Control anchor=null) {
        var main=owner as PairWindow??owner.FindForm() as PairWindow;
        if(main==null||main.IsDisposed||main.Disposing)return Task.FromResult(DialogResult.Cancel);
        return main.ShowInside(this,anchor);
    }
    internal void Close(){Finish(DialogResult.Cancel);}
    internal void Finish(DialogResult value){var end=End;if(end!=null)end(value);}
    internal void Complete(DialogResult value){End=null;result.TrySetResult(value);}
    protected override bool ProcessDialogKey(Keys key){
        if(key==Keys.Escape){Close();return true;}
        if(key==Keys.Enter&&AcceptButton!=null&&AcceptButton.Enabled){AcceptButton.PerformClick();return true;}
        return base.ProcessDialogKey(key);
    }
}

internal sealed partial class PairWindow {
    PageLayer inline;
    internal Task<DialogResult> ShowInside(InlinePage page,Control anchor) {
        if(resourcesDisposed||Disposing||IsDisposed||center!=null)return Task.FromResult(DialogResult.Cancel);
        CloseModes(true);CloseToolsDrawer();CloseTranslationDrawer();
        var layer=new PageLayer(this,page,anchor,inline);
        inline=layer;layer.Open();return page.Outcome;
    }
    void ClearInline(){
        while(inline!=null)inline.Dismiss(DialogResult.Cancel);
    }
    sealed class PageLayer : IMessageFilter {
        readonly PairWindow owner;
        internal readonly InlinePage Page;
        readonly PageLayer parent;
        readonly Control anchor;
        readonly Panel shell,content=new Panel {Margin=Padding.Empty};
        readonly ThemeScrollView scroll;
        readonly MotionTween motion=new MotionTween();
        readonly Label title;
        readonly Control previous;
        readonly IconButton back;
        bool closing;
        int P(int n){return n*owner.DeviceDpi/96;}
        internal PageLayer(PairWindow app,InlinePage page,Control origin,PageLayer parent){
            owner=app;Page=page;anchor=origin;this.parent=parent;previous=owner.ActiveControl;
            shell=page.FullPage?new Panel():new MotionCard();
            shell.Name="inline-"+page.GetType().Name;
            shell.Visible=false;shell.BackColor=Style.Background;
            content.BackColor=Style.Background;
            title=Style.Label(page.Text,14,Style.Text);title.AutoSize=false;title.TextAlign=ContentAlignment.MiddleLeft;title.UseMnemonic=false;
            back=new IconButton(page.FullPage?"back":"clear"){Dock=DockStyle.None,Borderless=true,
                AccessibleName=owner.ui.Get(page.FullPage?"back":"cancel"),Name="page-close"};
            back.Click+=(s,e)=>Dismiss(DialogResult.Cancel);
            shell.Controls.Add(title);shell.Controls.Add(back);
            page.Font=owner.Font;page.Dock=DockStyle.Fill;
            content.Controls.Add(page);
            scroll=new ThemeScrollView(content,owner.ui.Get("verticalScrollbar")){Dock=DockStyle.None,BackColor=Style.Background};
            shell.Controls.Add(scroll);
            page.End=Dismiss;
        }
        internal void Open(){
            owner.Controls.Add(shell);shell.BringToFront();
            owner.SizeChanged+=Changed;
            Application.AddMessageFilter(this);
            Place(0);
            shell.Visible=true;
            if(!Page.FullPage)motion.Run(0,1,145,v=>Place(1-v),frameHost:owner);
            Page.SelectNextControl(null,true,true,true,false);
            Page.Ready();
        }
        void Changed(object sender,EventArgs e){Place(0);}
        void Place(float amount){
            if(closing||owner.WindowState==FormWindowState.Minimized||owner.ClientSize.Width<100)return;
            var size=owner.ClientSize;
            int margin=P(9);
            int width=Page.FullPage?size.Width:Math.Min(P(Page.PreferredWidth),size.Width-2*margin);
            int head=P(Page.FullPage?60:48);
            int height=Page.FullPage?size.Height:Math.Min(P(Page.PreferredHeight)+head+margin,size.Height-2*margin);
            int left=(size.Width-width)/2,top=(size.Height-height)/2;
            if(!Page.FullPage&&anchor!=null&&!anchor.IsDisposed&&anchor.Visible){
                var a=owner.RectangleToClient(anchor.RectangleToScreen(anchor.ClientRectangle));
                left=Math.Max(margin,Math.Min(size.Width-width-margin,a.Left<width/2?a.Left:a.Right-width));
                top=Math.Max(margin,Math.Min(size.Height-height-margin,a.Top-height-P(6)));
            }
            shell.SetBounds(left,top+(int)(P(8)*amount),width,height);
            int inner=Math.Min(P(1010),width-2*margin);
            int x=(width-inner)/2;
            var icon=P(40);
            back.SetBounds(Page.FullPage?x:x+inner-icon,(head-icon)/2,icon,icon);
            title.SetBounds(x+(Page.FullPage?icon+P(12):P(14)),P(2),inner-icon-P(22),head-P(4));
            scroll.SetBounds(x,head,inner,Math.Max(1,height-head-margin));
            scroll.Reflow();
            content.Height=Math.Max(scroll.Height,P(Page.PreferredHeight));
        }
        internal void Dismiss(DialogResult value){
            if(closing||owner.inline!=this)return;
            closing=true;owner.inline=parent;Page.End=null;
            Application.RemoveMessageFilter(this);owner.SizeChanged-=Changed;motion.Dispose();
            // The caller reads the result before disposing the page.
            content.Controls.Remove(Page);
            shell.Dispose();
            if(!owner.resourcesDisposed&&previous!=null&&!previous.IsDisposed&&previous.CanFocus)previous.Focus();
            Page.Complete(value);
        }
        public bool PreFilterMessage(ref Message message){
            if(owner.inline!=this||closing)return false;
            if(message.Msg==0x100&&message.WParam.ToInt32()==(int)Keys.Escape&&owner.ContainsFocus){
                var input=Control.FromHandle(message.HWnd) as InputBox;
                if(input!=null&&input.Composing)return false;
                if(MotionPicker.DismissPopup(Page))return true;
                Dismiss(DialogResult.Cancel);return true;
            }
            if(!Page.FullPage&&(message.Msg==0x201||message.Msg==0x204||message.Msg==0x207)){
                Control target=Control.FromChildHandle(message.HWnd);
                if(target!=null&&target.FindForm()==owner&&target!=shell&&!shell.Contains(target)){
                    bool same=target==anchor;
                    Dismiss(DialogResult.Cancel);
                    return same;
                }
            }
            return false;
        }
        internal bool Key(Keys key) {
            if(key==Keys.Escape){if(!MotionPicker.DismissPopup(Page))Dismiss(DialogResult.Cancel);return true;}
            if(key==Keys.Tab||key==(Keys.Shift|Keys.Tab)){
                var control=Page.ActiveControl;
                while(control is ContainerControl&&((ContainerControl)control).ActiveControl!=null)
                    control=((ContainerControl)control).ActiveControl;
                if(!Page.SelectNextControl(control,key==Keys.Tab,true,true,true))back.Focus();
                return true;
            }
            return false;
        }
    }
}
}
