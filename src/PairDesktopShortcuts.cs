using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace VrLanguage {
internal enum DesktopShortcutAction { Record, Screenshot, Listen }

internal sealed partial class PairWindow {
    readonly Dictionary<Keys,int> desktopKeys=new Dictionary<Keys,int>();
    Dictionary<Keys,DesktopShortcutAction> desktopRoutes=new Dictionary<Keys,DesktopShortcutAction>();
    IntPtr desktopHotkeyWindow;
    bool editingDesktopShortcuts;

    void OpenDesktopShortcuts() {
        if(settingsOpen||resourcesDisposed) return;
        editingDesktopShortcuts=true;
        ReleaseDesktopHotkeys();
        try {
            using(var dialog=new DesktopShortcutWindow(ui,DesktopShortcutWindow.Read(settings),SaveDesktopShortcuts))
                dialog.ShowDialog(this);
        } finally {editingDesktopShortcuts=false;UpdateDesktopShortcuts();}
    }

    Dictionary<Keys,DesktopShortcutAction> DesktopRoutes(Settings configuration) {
        var selected=DesktopShortcutWindow.Read(configuration);
        var routes=new Dictionary<Keys,DesktopShortcutAction>();
        bool canRecord=configuration.DeviceId>=0&&configuration.Translation.IsConfigured&&
            (configuration.Recognition.IsConfigured||QuickPresets.CanReuseDeepSeekKey(configuration.Translation));
        if(canRecord&&selected[0]!=Keys.None) routes[selected[0]]=DesktopShortcutAction.Record;
        if(configuration.Translation.IsConfigured&&
            (configuration.Ocr.IsConfigured||QuickPresets.CanReuseDeepSeekKey(configuration.Translation))&&selected[1]!=Keys.None&&
            !routes.ContainsKey(selected[1])) routes[selected[1]]=DesktopShortcutAction.Screenshot;
        if(selected[2]!=Keys.None&&!routes.ContainsKey(selected[2])) routes[selected[2]]=DesktopShortcutAction.Listen;
        if(canRecord&&OvrRecordingBinding.HasConfiguredHotkey(OvrShortcutAction.Record))
            routes[DesktopShortcutWindow.OvrRecord]=DesktopShortcutAction.Record;
        return routes;
    }

    bool ReserveDesktopKey(Keys key) {
        if(desktopKeys.ContainsKey(key)) return true;
        if(!IsHandleCreated) return false;
        int id=150;
        while(desktopKeys.ContainsValue(id)) id++;
        uint modifiers=0x4000;
        if((key&Keys.Alt)!=0) modifiers|=1;
        if((key&Keys.Control)!=0) modifiers|=2;
        if((key&Keys.Shift)!=0) modifiers|=4;
        if(!RegisterHotKey(Handle,id,modifiers,(uint)(key&Keys.KeyCode))) return false;
        desktopHotkeyWindow=Handle;
        desktopKeys.Add(key,id);
        return true;
    }
    void ReleaseDesktopKey(Keys key) {
        UnregisterHotKey(desktopHotkeyWindow,desktopKeys[key]);
        desktopKeys.Remove(key);
    }
    void ReleaseDesktopHotkeys() {
        foreach(var key in desktopKeys.Keys.ToArray()) ReleaseDesktopKey(key);
        desktopHotkeyWindow=IntPtr.Zero;
        desktopRoutes.Clear();
    }
    void UpdateDesktopShortcuts() {
        if(voiceHotkeyStarted&&IsHandleCreated) {
            desktopRoutes=DesktopRoutes(settings);
            foreach(var key in desktopKeys.Keys.Where(key=>!desktopRoutes.ContainsKey(key)).ToArray()) ReleaseDesktopKey(key);
            foreach(var key in desktopRoutes.Keys) ReserveDesktopKey(key);
        }
        RefreshVoiceActions();
        RefreshCaptureButton();
        RefreshListenButton();
        ArrangeFooter();
    }
    string SaveDesktopShortcuts(Keys[] selected) {
        var next=settings.Clone();
        DesktopShortcutWindow.Write(next,selected);
        var old=DesktopShortcutWindow.Read(settings);
        var requested=selected.Where((key,index)=>key!=Keys.None&&key!=old[index]).ToArray();
        var staged=new List<Keys>();
        foreach(var key in requested) {
            if(desktopKeys.ContainsKey(key)) continue;
            if(!ReserveDesktopKey(key)) {
                foreach(var temporary in staged) ReleaseDesktopKey(temporary);
                return ui.Get("desktopShortcutOccupied",DesktopShortcutWindow.Display(key));
            }
            staged.Add(key);
        }
        try {next.Save();}
        catch {
            foreach(var temporary in staged) ReleaseDesktopKey(temporary);
            return ui.Get("saveFailed");
        }
        settings=next;
        UpdateDesktopShortcuts();
        return null;
    }
    bool DispatchDesktopHotkey(int id) {
        var registered=desktopKeys.FirstOrDefault(pair=>pair.Value==id);
        DesktopShortcutAction action;
        if(registered.Value!=id||id<150||!desktopRoutes.TryGetValue(registered.Key,out action)) return false;
        if(settingsOpen||showingOvrShortcut||editingDesktopShortcuts||resourcesDisposed) return true;
        switch(action) {
            case DesktopShortcutAction.Record:
                if(registered.Key!=DesktopShortcutWindow.OvrRecord||!VrRecordingShortcut()) ToggleRecording();
                break;
            case DesktopShortcutAction.Screenshot: BeginScreenshot();break;
            case DesktopShortcutAction.Listen:
                if(listenSession==null&&(!IsListenSourceSaved()||!settings.Translation.IsConfigured||!HasVoiceProvider()))
                    SetListeningExpanded(true);
                ToggleListening();
                break;
        }
        return true;
    }
    string DesktopShortcutText(DesktopShortcutAction action) {
        return DesktopShortcutWindow.Display(DesktopShortcutWindow.Read(settings)[(int)action]);
    }
    bool DesktopShortcutOccupied(DesktopShortcutAction action) {
        var key=DesktopShortcutWindow.Read(settings)[(int)action];
        return desktopRoutes.ContainsKey(key)&&!desktopKeys.ContainsKey(key);
    }
}

internal sealed class DesktopShortcutWindow : Form {
    internal const Keys OvrRecord=Keys.Control|Keys.Alt|Keys.S;
    readonly ShortcutField[] fields=new ShortcutField[3];
    readonly InterfaceText ui;
    readonly Label notice=Style.Label("",10,Style.Muted);

    internal DesktopShortcutWindow(InterfaceText ui,Keys[] initial,Func<Keys[],string> save) {
        this.ui=ui;
        PairUi.StyleForm(this);
        Text=ui.Get("desktopShortcuts");
        ClientSize=new Size(624,357);MinimumSize=new Size(596,383);
        MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;StartPosition=FormStartPosition.CenterParent;
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=7,Padding=new Padding(24,13,24,11)};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,155));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,88));
        foreach(int height in new[]{46,50,47,47,47,-1,45})
            layout.RowStyles.Add(new RowStyle(height<0?SizeType.Percent:SizeType.Absolute,height<0?100:height));
        Controls.Add(layout);
        var title=Style.Label(Text,19,Style.Text);
        layout.Controls.Add(title,0,0);layout.SetColumnSpan(title,3);
        var help=Style.Label(ui.Get("desktopShortcutHelp"),10,Style.Muted);
        help.AutoSize=false;help.Dock=DockStyle.Fill;
        layout.Controls.Add(help,0,1);layout.SetColumnSpan(help,3);
        var labels=new[]{"recordTool","screenshotTranslate","listenTitle"};
        for(int i=0;i<fields.Length;i++) {
            var caption=Style.Label(ui.Get(labels[i]),11,Style.Text);caption.Anchor=AnchorStyles.Left;
            var field=fields[i]=new ShortcutField(initial[i],ui.Get("desktopShortcutUnassigned"),message=>notice.Text=message?ui.Get("desktopShortcutInvalid"):"");
            field.AccessibleName=caption.Text;
            var surface=PairUi.CardField(field);surface.Margin=new Padding(4,3,6,6);
            var clear=PairUi.Action(ui.Get("desktopShortcutClear"),()=>{field.SetKeys(Keys.None);notice.Text="";});
            clear.Dock=DockStyle.Fill;
            layout.Controls.Add(caption,0,2+i);layout.Controls.Add(surface,1,2+i);layout.Controls.Add(clear,2,2+i);
        }
        notice.AutoSize=false;notice.Dock=DockStyle.Fill;
        layout.Controls.Add(notice,0,5);layout.SetColumnSpan(notice,3);
        var footer=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        var accept=PairUi.Action(ui.Get("save"),()=>{
            var values=fields.Select(field=>field.Value).ToArray();
            var distinct=values.Where(key=>key!=Keys.None).ToArray();
            if(distinct.Distinct().Count()!=distinct.Length) {notice.Text=ui.Get("desktopShortcutDuplicate");return;}
            if(values.Skip(1).Contains(OvrRecord)||distinct.Any(IsOvrReserved)) {notice.Text=ui.Get("desktopShortcutReserved");return;}
            string error=save(values);
            if(error==null) {DialogResult=DialogResult.OK;Close();}
            else notice.Text=error;
        });
        accept.BackColor=DesktopTheme.Current.Primary;accept.ForeColor=DesktopTheme.Current.OnPrimary;
        var cancel=PairUi.Action(ui.Get("cancel"),Close);
        footer.Controls.Add(accept);footer.Controls.Add(cancel);
        layout.Controls.Add(footer,0,6);layout.SetColumnSpan(footer,3);CancelButton=cancel;
    }
    static bool IsOvrReserved(Keys key) {
        return key==(Keys.Control|Keys.Alt|Keys.F13)||key==(Keys.Control|Keys.Alt|Keys.F14)||key==Keys.F19||key==Keys.F15;
    }
    internal static Keys[] Read(Settings settings) {
        return new[]{(Keys)settings.DesktopRecordShortcut,(Keys)settings.DesktopScreenshotShortcut,(Keys)settings.DesktopListenShortcut};
    }
    internal static void Write(Settings settings,Keys[] selected) {
        settings.DesktopRecordShortcut=(int)selected[0];settings.DesktopScreenshotShortcut=(int)selected[1];settings.DesktopListenShortcut=(int)selected[2];
    }
    internal static string Display(Keys key) {
        if(key==Keys.None) return "";
        return new KeysConverter().ConvertToInvariantString(key).Replace("+"," + ");
    }
    internal static bool IsAssignable(Keys value) {
        var key=value&Keys.KeyCode;
        var mods=value&Keys.Modifiers;
        if(key==Keys.None||key==Keys.ControlKey||key==Keys.ShiftKey||key==Keys.Menu||
            key==Keys.LWin||key==Keys.RWin||key==Keys.Escape||value==(Keys.Alt|Keys.F4)) return false;
        return key>=Keys.F1&&key<=Keys.F24||(mods&(Keys.Control|Keys.Alt))!=0;
    }
    sealed class ShortcutField : TextBox {
        readonly string placeholder;
        readonly Action<bool> invalid;
        internal Keys Value {get;private set;}

        internal ShortcutField(Keys initial,string placeholder,Action<bool> invalid) {
            this.placeholder=placeholder;this.invalid=invalid;
            BackColor=Style.Panel;ForeColor=Style.Text;ReadOnly=true;BorderStyle=BorderStyle.None;ShortcutsEnabled=false;
            SetKeys(initial);
        }
        internal void SetKeys(Keys key) {
            Value=key;
            Text=key==Keys.None?placeholder:Display(key);
            ForeColor=key==Keys.None?Style.Muted:Style.Text;
            SelectionLength=0;
        }
        protected override bool ProcessCmdKey(ref Message message,Keys data) {
            if(RecordKey(data)) return true;
            return base.ProcessCmdKey(ref message,data);
        }
        protected override void OnKeyDown(KeyEventArgs e) {
            if(RecordKey(e.KeyData)) e.Handled=e.SuppressKeyPress=true;
            else base.OnKeyDown(e);
        }
        bool RecordKey(Keys data) {
            var key=data&Keys.KeyCode;
            if(data==Keys.Tab||data==(Keys.Shift|Keys.Tab)||key==Keys.Escape||data==(Keys.Alt|Keys.F4)) return false;
            if(key==Keys.ControlKey||key==Keys.ShiftKey||key==Keys.Menu||key==Keys.LWin||key==Keys.RWin) return true;
            if(data==Keys.Back||data==Keys.Delete) {SetKeys(Keys.None);invalid(false);return true;}
            if(!IsAssignable(data)) {invalid(true);return true;}
            SetKeys(data);invalid(false);return true;
        }
    }
}
}
