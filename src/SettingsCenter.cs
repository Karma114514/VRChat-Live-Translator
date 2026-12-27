using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    SettingsCenter center;
    void OpenSettingsCenter(int initial=0,string message=null) {
        if(resourcesDisposed||IsDisposed||IsComposing()||screenshotOperation!=null||inline!=null)return;
        CloseModes(true);CloseToolsDrawer();CloseTranslationDrawer();
        if(center!=null) {
            center.Go(initial,message);
            return;
        }
        var next=new SettingsCenter(this,initial,message);
        center=next;
        next.Visible=false;next.Bounds=ClientRectangle;
        Controls.Add(next);
        next.BringToFront();
        next.Present();
    }
    void ReturnFromSettings(SettingsCenter page) {
        if(page!=center)return;
        center=null;
        page.Dispose();
        if(!resourcesDisposed&&!IsDisposed) {
            if(focusedEditor>=0&&editors[focusedEditor].CanFocus)editors[focusedEditor].Focus();
            else settingsButton.Focus();
        }
    }
    // The translator stays mounted and live. Merely navigating must never cancel an
    // utterance, start a translation, reset the input cursor or suspend SteamVR.
    // Keep the selected device and task row stable. Editor details are secondary.
    // Reserve 42 logical pixels for reset, 7 for gaps. Use the active theme's accent only for selection and commit.
    internal sealed partial class SettingsCenter : UserControl {
        const int GeneralPage=0,AudioPage=1,KeysPage=2,ServicesPage=3,SteamPage=4;
        internal static readonly string[] Sections={"hubGeneral","pcAudio","toolsShortcuts","pcServices","pcSteam"};
        static readonly string[] Symbols={"settings","voiceSend","keyboard","shotText","vr"};
        readonly PairWindow app;
        InterfaceText ui {get {return app.ui;}}
        readonly VrPanel wrist;
        sealed class Surface : Panel {
            internal Surface(){DoubleBuffered=true;Margin=Padding.Empty;}
        }
        readonly Panel nav=new Surface(),body=new Surface();
        readonly Tile[] tabs=new Tile[Sections.Length];
        readonly Tile back;
        readonly MotionPicker compact=new MotionPicker();
        readonly ThemeScrollView scroll;
        readonly Timer watch=new Timer {Interval=650};
        readonly Font heading=new Font("Microsoft YaHei UI",16,FontStyle.Bold);
        readonly Font strong=new Font("Microsoft YaHei UI",11,FontStyle.Bold);
        readonly Font detail=new Font("Microsoft YaHei UI",9.5f);
        readonly ToolTip tips=new ToolTip {AutoPopDelay=9000};
        Settings Current {get {return app.settings;}}
        string notice="";
        bool loading,queued,closed,scrollTop,started,connected,remoteEdit;
        int top,x,w;
        internal int Section {get;private set;}
        int P(int value) {return (int)Math.Round(value*Math.Max(96,DeviceDpi)/96.0);}
        DesktopTheme Theme {get {return DesktopTheme.Current;}}
        string T(string name) {return ui.Get(name);}
        internal SettingsCenter(PairWindow owner,int page,string message) {
            app=owner;wrist=app.GetVrPanel();Section=page;notice=message??"";
            Name="embedded-settings";Dock=DockStyle.Fill;Margin=Padding.Empty;
            AutoScaleMode=AutoScaleMode.None;Font=owner.Font;
            DoubleBuffered=true;
            scroll=new ThemeScrollView(body,T("settings"));
            Controls.Add(scroll);Controls.Add(nav);
            back=new Tile(T("back"),"back",Back){Name="back",Nav=true};
            nav.Controls.Add(back);
            for(int i=0;i<Sections.Length;i++){
                int id=i;
                tabs[i]=new Tile(T(Sections[i]),Symbols[i],()=>Go(id)){Name="nav-"+i,Nav=true};
                nav.Controls.Add(tabs[i]);
            }
            nav.Controls.Add(compact);
            compact.SelectedIndexChanged+=(s,e)=>{if(!loading&&compact.SelectedIndex>=0)Go(compact.SelectedIndex);};
            Resize+=(s,e)=>{if(started&&!loading&&app.WindowState!=FormWindowState.Minimized)RefreshSoon();};
            watch.Tick+=(s,e)=>{
                if(closed)return;
                if(Section==SteamPage){UpdateSteam();return;}
                if(EditingKeys&&keyLearning&&(!wrist.Connected||unchecked((uint)(Environment.TickCount-keyStarted))>9300)) {
                    wrist.LearnKeys(null);Learned(null);return;
                }
                if(Section==KeysPage&&(remoteEdit!=wrist.WristEditing||connected!=wrist.Connected))RefreshSoon();
            };
        }
        internal void Present() {
            started=true;Render();
            Visible=true;back.Focus();
            if(Section==AudioPage)RefreshDevices();
        }
        internal void RefreshSoon(bool fromTop=false) {
            if(closed||IsDisposed||!started||!IsHandleCreated)return;
            scrollTop|=fromTop;
            if(queued||loading)return;
            queued=true;BeginInvoke(new Action(()=>{queued=false;if(!closed&&!IsDisposed)Render();}));
        }
        internal void Go(int page,string message=null) {
            if(closed||page<0||page>=Sections.Length)return;
            if(Section==page&&String.IsNullOrEmpty(message))return;
            if(!CanLeave(page))return;
            animateRows=false;if(Section==KeysPage)StopEditing();
            if(Section==SteamPage){diagnostic=null;diagnosticOpen=false;hand=0;}
            if(Section==ServicesPage)LeaveServices();
            if(Section==AudioPage)LeaveAudio();
            filter="";showFilter=false;advanced=false;filterCaret=-1;
            Section=page;notice=message??"";RefreshSoon(true);
            if(page==AudioPage)RefreshDevices();
        }
        void Close(){if(!closed&&CanLeave(-1))app.ReturnFromSettings(this);}
        void Change(Action<Settings> write) {
            notice=app.ApplyWorkspaceSettings(write)?"":T("saveFailed");RefreshSoon();
        }
        internal void SharedChanged(Settings before,Settings after) {
            if(Section==KeysPage&&!EditingKeys&&!filterFocused&&
                !ShortcutPlan.SameMap(before.VrBindings,after.VrBindings))RefreshSoon();
            if(Section==AudioPage&&(before.DeviceId!=after.DeviceId||before.DeviceName!=after.DeviceName||
                before.VoiceSendOutput!=after.VoiceSendOutput)||Section==SteamPage||
                Section==KeysPage&&!EditingKeys&&!filterFocused&&before.VrSeparateReplyKeys!=after.VrSeparateReplyKeys||
                Section==GeneralPage&&before.DesktopAppearance!=after.DesktopAppearance)RefreshSoon();
        }
        protected override bool ProcessDialogKey(Keys key) {
            if(key==Keys.Tab||key==(Keys.Shift|Keys.Tab)) {
                Control focus=ActiveControl;
                while(focus is ContainerControl&&((ContainerControl)focus).ActiveControl!=null)focus=((ContainerControl)focus).ActiveControl;
                return SelectNextControl(focus,key==Keys.Tab,true,true,true);
            }
            return base.ProcessDialogKey(key);
        }
        void Navigation() {
            int width=Math.Max(P(192),Sections.Max(k=>InterfaceCaption.Width(T(k),Font))+P(91));
            bool narrow=ClientSize.Width-width<P(500);
            nav.Dock=narrow?DockStyle.Top:DockStyle.Left;
            if(narrow)nav.Height=P(68);else nav.Width=width;
            nav.BackColor=Theme.Rail;
            int left=P(12),bw=narrow?Math.Min(P(165),InterfaceCaption.Width(T("back"),Font)+P(73)):width-2*left;
            back.Text=T("back");back.AccessibleName=back.Text;
            back.SetBounds(left,P(12),bw,P(43));
            compact.Visible=narrow;
            if(narrow){
                compact.Dock=DockStyle.None;
                compact.SetBounds(left*2+bw,P(12),Math.Max(P(110),nav.Width-bw-3*left),P(43));
                compact.AccessibleName=T("settings");
                compact.SetChoices(Sections.Select(T).ToArray(),Section);
            }
            for(int i=0;i<tabs.Length;i++) {
                var tab=tabs[i];tab.Visible=!narrow;
                tab.Text=T(Sections[i]);tab.AccessibleName=tab.Text;
                if((i==Section)!=tab.Selected){tab.Selected=i==Section;tab.Invalidate();}
                if(!narrow)tab.SetBounds(left,P(82+52*i),width-left*2,P(47));
            }
        }
        // Keyed controls retain HWND, focus, IME, scroll and animation. Only elements
        // that actually enter or leave the active page are attached or disposed.
        readonly Dictionary<string,Control> parts=new Dictionary<string,Control>();
        readonly HashSet<string> used=new HashSet<string>();
        readonly Dictionary<string,int> counts=new Dictionary<string,int>();
        string Next(string kind){
            int index;counts.TryGetValue(kind,out index);counts[kind]=index+1;return kind+index;
        }
        TControl Keep<TControl>(string key,Func<TControl> build) where TControl:Control {
            string id=Section+"/"+key;
            if(!used.Add(id))throw new InvalidOperationException("Duplicate settings control "+id);
            Control item;
            if(!parts.TryGetValue(id,out item)){item=build();parts[id]=item;}
            return (TControl)item;
        }
        void DropUnused(){
            foreach(string key in parts.Keys.Where(k=>!used.Contains(k)).ToArray()){
                Control item=parts[key];parts.Remove(key);
                if(!item.IsDisposed){tips.SetToolTip(item,null);item.Dispose();}
            }
        }
        void Render() {
            if(loading||closed||!started||ClientSize.Width<1)return;
            loading=true;
            int offset=scrollTop?0:scroll.Offset;scrollTop=false;
            var previous=body.Controls.Cast<Control>().ToDictionary(c=>c,c=>c.Top);
            bool changing=animateRows&&MotionTween.Enabled&&Visible;
            animateRows=false;slide.Stop();
            foreach(var c in previous.Keys)if(c.Region!=null&&clipped.Contains(c))c.Region=null;
            clipped.Clear();
            used.Clear();counts.Clear();tabOrder=0;
            nav.SuspendLayout();body.SuspendLayout();
            try {
                BackColor=body.BackColor=Theme.Background;ForeColor=Theme.Text;
                Navigation();PerformLayout();scroll.Reflow();
                int available=Math.Max(1,scroll.ViewportWidth),margin=P(available<P(570)?14:32);
                w=Math.Max(1,Math.Min(P(870),available-margin*2));x=(available-w)/2;top=P(19);
                var title=Title(T(Section==ServicesPage&&custom?"settingsEndpoints":Sections[Section]),heading,false,"title");
                int space=0;
                int height=Math.Max(P(48),InterfaceCaption.WrappedHeight(title.Text,heading,w-space)+P(10));
                Put(body,title,x,top,w-space,height);top+=height+P(15);
                connected=wrist.Connected;remoteEdit=wrist.WristEditing;
                watch.Enabled=Section==KeysPage||Section==SteamPage;
                if(notice.Length!=0&&Section==GeneralPage)Note(notice,true);
                confirmationShown=false;
                switch(Section){
                    case GeneralPage:General();break;
                    case AudioPage:Audio();break;
                    case KeysPage:Shortcuts();break;
                    case ServicesPage:Services();break;
                    case SteamPage:Steam();break;
                }
                if(Section!=GeneralPage&&Section!=KeysPage&&notice.Length!=0)Note(notice,true);
                ConfirmHere();revealConfirm=false;
                DropUnused();
            } finally {body.ResumeLayout(true);nav.ResumeLayout(true);loading=false;}
            scroll.Reflow();body.Height=top+P(24);
            scroll.SetScroll(editReveal>=0?editReveal:offset);editReveal=-1;
            RestoreFilter();
            if(changing)AnimateChanges(previous);
        }
        readonly MotionTween slide=new MotionTween();
        bool animateRows;
        readonly HashSet<Control> clipped=new HashSet<Control>();
        void AnimateChanges(Dictionary<Control,int> old){
            var rows=body.Controls.Cast<Control>().Select(c=>new{c,end=c.Top,start=old.ContainsKey(c)?old[c]:c.Top-P(9),fresh=!old.ContainsKey(c)})
                .Where(r=>r.start!=r.end).ToArray();
            slide.Run(0,1,195,t=>{
                if(closed)return;
                body.SuspendLayout();
                try{
                    foreach(var r in rows){
                        if(r.c.IsDisposed)continue;
                        r.c.Top=r.start+(int)Math.Round((r.end-r.start)*t);
                        if(!r.fresh)continue;
                        clipped.Add(r.c);
                        r.c.Region=t>=1?null:new Region(new Rectangle(0,0,r.c.Width,(int)Math.Round(r.c.Height*t)));
                    }
                }finally{body.ResumeLayout(false);}
            },frameHost:this);
        }
        int tabOrder;
        void Put(Control root,Control child,int left,int y,int width,int height) {
            if(child.Parent!=root){
                child.Margin=Padding.Empty;child.Dock=DockStyle.None;child.Anchor=AnchorStyles.Top|AnchorStyles.Left;
            }
            child.SetBounds(left,y,Math.Max(1,width),Math.Max(1,height));
            child.TabIndex=tabOrder++;
            if(child.Parent!=root)root.Controls.Add(child);
        }
        Label Title(string text,Font font,bool muted=false,string id=null) {
            var label=Keep(id??Next("label"),()=>new ThemeLabel{AutoSize=false,TextAlign=ContentAlignment.MiddleLeft,
                UseMnemonic=false,BackColor=Color.Transparent});
            label.Text=text;label.Font=font;label.ForeColor=muted?Theme.Muted:Theme.Text;return label;
        }
        void Group(string name) {
            top+=P(10);int h=Math.Max(P(27),InterfaceCaption.WrappedHeight(name,detail,w)+P(8));
            Put(body,Title(name,detail,true),x,top,w,h);top+=h+P(5);
        }
        void Note(string text,bool emphasis=false) {
            if(String.IsNullOrEmpty(text))return;
            int h=InterfaceCaption.WrappedHeight(text,detail,w-P(12))+P(15);
            var note=Title(text,detail,true);if(emphasis)note.ForeColor=Theme.Accent;
            Put(body,note,x+P(4),top,w-P(10),h);top+=h+P(4);
        }
        Button ButtonFor(string text,Action click,bool active=false,string id=null) {
            var button=Keep(id==null?Next("command"):"button-"+id,()=>{
                MotionButton b=null;
                b=(MotionButton)PairUi.Action("",()=>{if(!closed&&!loading)((Action)b.Tag)();});
                b.Font=Font;b.AutoSize=false;return b;
            });
            button.Text=text;button.Name=id??"";button.Tag=click;
            button.BackColor=active?Theme.Primary:Theme.Button;
            button.ForeColor=active?Theme.OnPrimary:Theme.Text;
            button.FlatAppearance.BorderColor=active?Theme.Primary:Theme.Border;
            return button;
        }
        void Line(params Control[] controls) {
            int gap=P(7),n=controls.Length,cw=(w-gap*(n-1))/n,h=P(42);
            if(n==1) {
                var item=controls[0];
                int width=Math.Min(w,Math.Max(P(152),InterfaceCaption.Width(item.Text,Font)+P(38)));
                h=Math.Max(h,InterfaceCaption.WrappedHeight(item.Text,Font,width-P(20))+P(16));
                Put(body,item,x+w-width,top,width,h);top+=h+gap;return;
            }
            int cols=n;
            if(n>2&&cw<P(152)&&controls.Any(c=>InterfaceCaption.Width(c.Text,Font)>cw-P(22))){
                cols=(n+1)/2;cw=(w-gap*(cols-1))/cols;
            }
            foreach(var c in controls)h=Math.Max(h,InterfaceCaption.WrappedHeight(c.Text,Font,cw-P(24))+P(16));
            for(int i=0;i<n;i++)Put(body,controls[i],x+(cw+gap)*(i%cols),top+i/cols*(h+gap),i==n-1?w-(cw+gap)*(i%cols):cw,h);
            top+=(h+gap)*((n+cols-1)/cols);
        }
        void Row(string title,Control content,int ideal=295) {
            int available=Math.Min(P(ideal),w*56/100);
            bool stacked=!(content is ThemeSwitch)&&(w<P(505)||InterfaceCaption.Width(title,Font)>w-available-P(48));
            int th=InterfaceCaption.WrappedHeight(title,Font,stacked?w-P(32):w-available-P(44))+P(12);
            if(stacked)available=w-P(22);
            int field=content is TextBox||content is ThemeSwitch||content is MotionCard?P(40):Math.Max(P(40),InterfaceCaption.WrappedHeight(content.Text,Font,available-P(46))+P(16));
            int h=stacked?th+field+P(14):Math.Max(th,field)+P(16);
            string id="row/"+content.Name;
            var row=Keep(id,()=>new MotionCard());
            row.BackColor=Theme.Panel;
            Put(body,row,x,top,w,h);
            Put(row,Title(title,Font,false,"caption/"+id),P(15),stacked?P(2):0,stacked?w-P(30):w-available-P(38),stacked?th:h);
            Put(row,content,w-available-P(11),stacked?th+P(3):(h-field)/2,available,field);top+=h+P(6);
        }
        ThemeSwitch Toggle(string key,bool selected,Action change,bool enabled=true) {
            var toggle=Keep("toggle/"+key,()=>{
                var t=new ThemeSwitch{Name=key,Text=""};
                t.CheckedChanged+=(s,e)=>{if(!loading&&!closed){((Action)t.Tag)();RefreshSoon();}};return t;
            });
            toggle.AccessibleName=T(key);toggle.Tag=change;toggle.Checked=selected;toggle.Enabled=enabled;
            Row(T(key),toggle,46);return toggle;
        }
        MotionPicker Picker(string label,string[] values,int selected,Action<int> select,string id=null) {
            var field=Keep("pick/"+(id??label),()=>{
                var p=new MotionPicker{Name=id??label};
                p.SelectedIndexChanged+=(s,e)=>{if(!loading&&!closed&&p.SelectedIndex>=0){((Action<int>)p.Tag)(p.SelectedIndex);RefreshSoon();}};
                return p;
            });
            field.Tag=select;field.AccessibleName=label;field.CornerRadius=P(8);
            field.SetChoices(values,selected);
            return field;
        }
        void Link(string title,string icon,Action action,string value="",string sub="",string name="",bool marked=false,Action resetRow=null) {
            var link=Keep("link/"+(name.Length==0?title:name),()=>new Tile(title,icon,action));
            bool binding=name.StartsWith("kb-")||name.StartsWith("pad-");
            int span=w-(binding?P(48):0);link.ReserveReset=binding;
            int h=link.NeededFor(title,value,sub,marked,span,Font,detail,strong,P(100)/100f);
            link.Command=action;link.Name=name;link.AccessibleName=title+" "+value;
            Put(body,link,x,top,w,h);
            if(resetRow!=null){
                var reset=ButtonFor("↺",resetRow,false,"reset-"+name);
                reset.AccessibleName=T("keyReset")+" · "+title;tips.SetToolTip(reset,reset.AccessibleName);
                Put(link,reset,w-P(84),(h-P(38))/2,P(38),P(38));
            }
            top+=h+P(5);
            string hint=value.Length==0?"":title+" · "+value;
            if(tips.GetToolTip(link)!=hint)tips.SetToolTip(link,hint);
        }
        sealed class Tile : MotionButton {
            internal bool Nav,Selected,Important,ReserveReset;
            internal string Value="",Sub="";
            internal Font SmallFont;
            readonly string glyph;
            internal Action Command;
            internal Tile(string name,string icon,Action action) {
                glyph=icon;Text=name;UseMnemonic=false;Cursor=Cursors.Hand;
                FlatStyle=FlatStyle.Flat;Command=action;Click+=(s,e)=>Command();
            }
            static int ValueWidth(int width,string text,Font font,float scale) {
                return text.Length==0?0:Math.Min((int)(width*.44f),InterfaceCaption.Width(text,font)+(int)(30*scale));
            }
            int measureWidth,measureHeight;
            float measureScale;
            internal int NeededFor(string text,string value,string sub,bool marked,int width,Font f,Font small,Font bold,float scale) {
                Font title=marked?bold:f;
                bool unchanged=Value==value&&Sub==sub&&Important==marked&&Text==text;
                if(unchanged&&measureHeight!=0&&measureWidth==width&&measureScale==scale&&Font==title&&SmallFont==small)
                    return measureHeight;
                measureWidth=width;measureScale=scale;
                if(!unchanged)Invalidate();
                Text=text;Value=value;Sub=sub;Important=marked;SmallFont=small;Font=title;
                int right=ValueWidth(width,Value,f,scale);
                int left=width-right-(int)(102*scale);
                int h=InterfaceCaption.WrappedHeight(Text,title,left)+(Sub.Length>0?
                    InterfaceCaption.WrappedHeight(Sub,small,left)+(int)(7*scale):0);
                if(right>0)h=Math.Max(h,InterfaceCaption.WrappedHeight(Value,f,right-(int)(16*scale))+(int)(10*scale));
                measureHeight=Math.Max((int)(52*scale),h+(int)(22*scale));
                return measureHeight;
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;var theme=DesktopTheme.Current;
                float s=g.DpiX/96f;int pad=(int)(14*s);
                g.Clear(Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
                var baseColor=Nav?(Selected?theme.Highlight:theme.Rail):(Important?theme.Result:theme.Panel);
                var ink=Enabled?theme.Text:theme.Disabled;
                using(var path=MotionCard.Rounded(new Rectangle(0,0,Width-1,Height-1),(int)(10*s)))
                using(var brush=new SolidBrush(baseColor))
                using(var glow=new SolidBrush(Color.FromArgb((int)(44*HoverLevel),theme.Accent)))
                using(var pen=new Pen(Focused&&ShowFocusCues?theme.Accent:Nav?baseColor:theme.Border)) {
                    g.FillPath(brush,path);g.FillPath(glow,path);g.DrawPath(pen,path);
                }
                Glyph(g,glyph,(int)(24*s),Height/2,s,Selected||Important?theme.Accent:ink);
                int left=(int)(46*s);
                if(Nav) {InterfaceCaption.Draw(g,Text,Font,new Rectangle(left,1,Width-left-pad,Height-2),Selected?theme.Accent:ink);return;}
                int contentWidth=Width-(ReserveReset?(int)(48*s):0);
                int end=contentWidth-(int)(37*s);
                Glyph(g,"optionsDown",Width-(int)(20*s),Height/2,s,theme.Muted);
                if(Value.Length>0) {
                    var font=Parent.Font;
                    int width=ValueWidth(contentWidth,Value,font,s);
                    var rc=new Rectangle(end-width,(Height-(int)(32*s))/2,width,(int)(32*s));
                    if(InterfaceCaption.Width(Value,font)+pad<width&&Important) {
                        using(var brush=new SolidBrush(theme.Highlight))
                        using(var path=MotionCard.Rounded(rc,(int)(7*s)))g.FillPath(brush,path);
                    }
                    InterfaceCaption.Draw(g,Value,font,new Rectangle(end-width,2,width,Height-4),Important?theme.Accent:ink,TextFormatFlags.HorizontalCenter);
                    end-=width;
                }
                int cut=Sub.Length==0?0:InterfaceCaption.WrappedHeight(Sub,SmallFont,end-left-pad)+(int)(6*s);
                InterfaceCaption.Draw(g,Text,Font,new Rectangle(left,2,end-left-pad,Height-cut-4),ink);
                if(cut>0)InterfaceCaption.Draw(g,Sub,SmallFont,new Rectangle(left,Height-cut-(int)(9*s),end-left-pad,cut),theme.Muted);
            }
            static void Glyph(Graphics g,string icon,int x,int y,float scale,Color ink) {
                var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
                using(var p=new Pen(ink,1.55f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})UiGlyph.Draw(g,p,icon);
                g.Restore(state);
            }
        }

        void Range(string caption,int current,int min,int max,int reset,Action<int> save) {
            Group(caption);
            var number=Title(current+"%",Font);
            number.TextAlign=ContentAlignment.MiddleCenter;
            var rail=Keep("rail",()=>new ValueRail{Min=min,Max=max,AccessibleName=caption,Name="slider"});
            if(rail.Number!=current){rail.Number=current;rail.Invalidate();}
            Action<int> set=n=>{
                n=Math.Max(min,Math.Min(max,n));
                if(n==rail.Number)return;
                rail.Number=n;rail.Invalidate();number.Text=n+"%";save(n);
            };
            rail.Changed=set;
            var minus=ButtonFor("−",()=>set(rail.Number-5));
            var plus=ButtonFor("+",()=>set(rail.Number+5));
            var restore=ButtonFor("↺",()=>set(reset));
            restore.AccessibleName=T("keyReset");tips.SetToolTip(restore,T("keyReset"));
            int h=P(39);
            Put(body,minus,x,top,h,h);
            Put(body,rail,x+P(50),top,w-P(225),h);
            Put(body,plus,x+w-P(164),top,h,h);
            Put(body,number,x+w-P(121),top,P(76),h);
            Put(body,restore,x+w-h,top,h,h);
            top+=P(52);
        }
        sealed class ValueRail : Control {
            internal int Min,Max,Number;
            internal Action<int> Changed;
            internal ValueRail() {DoubleBuffered=true;TabStop=true;Cursor=Cursors.Hand;AccessibleRole=AccessibleRole.Slider;}
            int R {get{return Math.Max(7,Height/5);}}
            void MoveThumb(int x) {Changed(Min+(int)Math.Round((x-R)*(Max-Min)/(double)(Math.Max(1,Width-R*2)*5))*5);}
            protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left){Focus();Capture=true;MoveThumb(e.X);}}
            protected override void OnMouseMove(MouseEventArgs e){if(Capture&&e.Button==MouseButtons.Left)MoveThumb(e.X);}
            protected override void OnMouseUp(MouseEventArgs e){if(e.Button==MouseButtons.Left){MoveThumb(e.X);Capture=false;}}
            protected override bool ProcessCmdKey(ref Message msg,Keys key){
                if(key==Keys.Left||key==Keys.Right){Changed(Number+(key==Keys.Right?5:-5));return true;}
                return base.ProcessCmdKey(ref msg,key);
            }
            protected override void OnPaint(PaintEventArgs e) {
                var theme=DesktopTheme.Current;
                var g=e.Graphics;g.Clear(Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
                int y=Height/2,r=R,x=r+(Width-2*r)*(Number-Min)/(Max-Min);
                using(var line=new Pen(theme.Highlight,Math.Max(3,r/2)))g.DrawLine(line,r,y,Width-r,y);
                using(var line=new Pen(theme.Primary,Math.Max(3,r/2)))g.DrawLine(line,r,y,x,y);
                using(var brush=new SolidBrush(theme.Primary))g.FillEllipse(brush,x-r,y-r,r*2-1,r*2-1);
                if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
            }
        }

        internal void Back(){
            if(CancelInline())return;
            if(Section==ServicesPage&&custom){ChooseRoute(0,false);return;}
            Close();
        }
        bool CancelInline(){
            if(confirm!=null){confirm=null;RefreshSoon();return true;}
            if(serviceWork!=null){CancelCheck();return true;}
            if(checking.Any(c=>c!=null)){pending=-1;for(int i=0;i<4;i++)if(checking[i]!=null)CancelRow(i);RefreshSoon();return true;}
            if(sample!=null){sample.Cancel();return true;}
            return false;
        }
        bool CanLeave(int page) {
            if(installing){notice=T("voiceCableInstalling");RefreshSoon();return false;}
            if(Section==ServicesPage&&ServiceDirty) {
                Ask(T("pcDiscard"),T("pcDiscardAction"),()=>{
                    ClearDraft();
                    if(page<0)Close();else Go(page);
                });return false;
            }
            confirm=null;
            return true;
        }
        bool revealConfirm,confirmationShown;
        void ConfirmHere(){
            if(confirm==null||confirmationShown)return;
            confirmationShown=true;
            Confirmation();
            if(revealConfirm)editReveal=Math.Max(scroll.Offset,top+P(6)-scroll.Height);
        }
        Action confirm;
        string prompt="",accept="";
        void Ask(string text,string yes,Action perform){
            prompt=text;accept=yes;confirm=perform;revealConfirm=true;RefreshSoon();
        }
        void Confirmation(){
            Note(prompt,true);
            Line(ButtonFor(T("cancel"),()=>{confirm=null;RefreshSoon();},false,"no"),
                 ButtonFor(accept,()=>{var run=confirm;confirm=null;if(run!=null)run();RefreshSoon();},true,"yes"));
            top+=P(12);
        }
        void General(){
            var codes=InterfaceText.Supported.ToArray();
            Row(T("appLanguage"),Picker(T("appLanguage"),codes.Select(c=>PairLanguage.Get(c).NativeName).ToArray(),
                Array.IndexOf(codes,ui.Code),i=>{
                    notice=app.SetInterfaceLanguage(codes[i])?"":T("saveFailed");
                },"interface"));
            Group(T("appearance"));
            int gap=P(10),card=(w-2*gap)/3;
            var themes=DesktopTheme.Choices;
            bool list=card<P(116)||themes.Any(t=>InterfaceCaption.Width(T("theme."+t),Font)>card-P(18));
            int h=P(list?58:124);
            for(int i=0;i<themes.Length;i++){
                var theme=DesktopTheme.FromId(themes[i]);
                var choice=Keep("theme/"+theme.Id,()=>{
                    var button=new SampleButton(theme);
                    button.Click+=(s,e)=>{if(!app.SetAppearance(theme))notice=T("saveFailed");RefreshSoon();};
                    return button;
                });
                choice.Name="theme-"+theme.Id;choice.Text=T("theme."+theme.Id);
                choice.UpdateStyle(list,theme==Theme);
                Put(body,choice,x+(list?0:i*(card+gap)),top+(list?i*(h+gap):0),list?w:card,h);
            }
            top+=(list?3*(h+gap):h)+P(18);
            Note(ui.Get("settingsVersion",Program.DisplayVersion));
        }
        sealed class SampleButton : MotionButton {
            readonly DesktopTheme preview;
            bool list,active;
            internal SampleButton(DesktopTheme theme){preview=theme;Cursor=Cursors.Hand;FlatStyle=FlatStyle.Flat;UseMnemonic=false;}
            internal void UpdateStyle(bool row,bool chosen){
                if(list!=row||active!=chosen){list=row;active=chosen;Invalidate();}
                AccessibleName=Text;
            }
            protected override void OnPaint(PaintEventArgs e){
                var t=DesktopTheme.Current;var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                g.Clear(Parent.BackColor);
                int d=Math.Max(6,DeviceDpi/10),left=d+3,top=d+2;
                using(var shape=MotionCard.Rounded(new Rectangle(1,1,Width-3,Height-3),d+1))
                using(var brush=new SolidBrush(active?t.Highlight:t.Panel))
                using(var line=new Pen(active||HoverLevel>.2||Focused&&ShowFocusCues?t.Accent:t.Border,active?2:1)){
                    g.FillPath(brush,shape);g.DrawPath(line,shape);
                }
                int w=list?d*7:Width-left*2,h=list?Height-2*top:Height-d*6;
                using(var r=MotionCard.Rounded(new Rectangle(left,top,w,h),d/2))
                using(var fill=new SolidBrush(preview.Background))
                using(var p=new Pen(preview.Border)){
                    g.FillPath(fill,r);g.DrawPath(p,r);
                }
                using(var surface=new SolidBrush(preview.Result))
                using(var ink=new SolidBrush(preview.Text))
                using(var primary=new SolidBrush(preview.Primary)){
                    g.FillRectangle(surface,left+w/2,top+h/8,w*4/10,h*3/4);
                    g.FillRectangle(ink,left+w/10,top+h/4,w/4,Math.Max(2,h/16));
                    g.FillRectangle(ink,left+w/10,top+h/4+h/6,w/6,Math.Max(2,h/16));
                    g.FillRectangle(primary,left+w*6/10,top+h/4,w/5,h/8);
                }
                var text=list?new Rectangle(w+left+d,0,Width-w-left-2*d,Height):
                    new Rectangle(d,top+h,Width-2*d,Height-top-h);
                InterfaceCaption.Draw(g,Text,Font,text,active?t.Accent:t.Text,list?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter);
            }
        }

        bool diagnosticOpen;
        int hand;
        VrOptions diagnostic;
        string lastSteam="";
        InputBox report;
        void Steam(){
            if(diagnostic==null)diagnostic=new VrOptions(ui,()=>Current,wrist);
            bool enabled=Current.VrOverlayEnabled;
            Toggle("hubOverlay",enabled,()=>{
                try{app.SetVrOverlay(!Current.VrOverlayEnabled);notice="";}
                catch{notice=T("saveFailed");}
            });
            Note(diagnostic.Status);
            lastSteam=diagnostic.Status+"/"+wrist.Recalled;
            var find=KeyButton(wrist.Recalled?"pcReturnWrist":"pcFind",()=>{wrist.ToggleRecall();RefreshSoon();});
            find.Enabled=enabled;Line(find);
            Group(T("hubDiagnostics"));
            if(hand==0)hand=Current.VrAnchorHand==2?2:1;
            var side=Picker(T("pcWrist"),new[]{T("pcLeft"),T("pcRight")},hand-1,i=>hand=i+1,"hand");
            Line(side,KeyButton("pcRestore",()=>{
                try {app.SaveVrPlacement(hand,default(VrTransform));wrist.InvalidatePlacement();notice=T("pcRestored");}
                catch {notice=T("saveFailed");}RefreshSoon();
            }));
            Link(T("pcDiagnostics"),"vr",()=>{diagnosticOpen=!diagnosticOpen;animateRows=true;RefreshSoon();},diagnosticOpen?T("pcFold"):T("hubOpen"),"","diagnostic-toggle");
            if(!diagnosticOpen)return;
            report=Keep("diag",()=>new InputBox {Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.None,
                Font=detail,BorderStyle=BorderStyle.None,Name="diagnostics",BackColor=Theme.Panel,ForeColor=Theme.Text});
            var wrap=Keep("report",()=>Style.Scrollable(report));
            wrap.Padding=new Padding(P(12));
            Put(body,wrap,x,top,w,P(232));top+=P(242);
            UpdateReport();
            Line(KeyButton("pcCopyReport",()=>{
                try{app.writeClipboard(ReportText());notice=T("copied");}catch{notice=T("clipboardBusy");}
                RefreshSoon();
            }));
        }
        string ReportText(){return diagnostic.DiagnosticReport()+(app.speechTrace.Length==0?"":Environment.NewLine+app.speechTrace);}
        void UpdateReport() {
            if(!diagnosticOpen||report==null||report.IsDisposed)return;
            string fresh=ReportText();
            if(report.Text==fresh)return;
            int pos=report.SelectionStart,n=report.SelectionLength,first=report.FirstLine;
            report.Text=fresh;report.Select(Math.Min(pos,fresh.Length),n);
            if(first>0)report.ScrollToLine(first);
        }
        void UpdateSteam() {
            if(diagnostic==null)return;
            if(lastSteam!=diagnostic.Status+"/"+wrist.Recalled)RefreshSoon();else UpdateReport();
        }
        protected override void Dispose(bool disposing) {
            if(disposing&&!closed) {
                closed=true;slide.Dispose();watch.Stop();StopEditing();LeaveServices();LeaveAudio();
                watch.Dispose();tips.Dispose();
                foreach(var c in parts.Values.Where(c=>c.Parent==null&&!c.IsDisposed))c.Dispose();
                parts.Clear();heading.Dispose();strong.Dispose();detail.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
}
