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

    Dictionary<Keys,DesktopShortcutAction> DesktopRoutes(Settings configuration) {
        var selected=DesktopShortcutRules.Read(configuration);
        var routes=new Dictionary<Keys,DesktopShortcutAction>();
        bool canRecord=configuration.DeviceId>=0&&configuration.Translation.IsConfigured&&
            (configuration.Recognition.IsConfigured||QuickPresets.CanReuseDeepSeekKey(configuration.Translation));
        if(canRecord&&selected[0]!=Keys.None) routes[selected[0]]=DesktopShortcutAction.Record;
        if(configuration.Translation.IsConfigured&&
            (configuration.Ocr.IsConfigured||QuickPresets.CanReuseDeepSeekKey(configuration.Translation))&&selected[1]!=Keys.None&&
            !routes.ContainsKey(selected[1])) routes[selected[1]]=DesktopShortcutAction.Screenshot;
        if(selected[2]!=Keys.None&&!routes.ContainsKey(selected[2])) routes[selected[2]]=DesktopShortcutAction.Listen;
        if(canRecord&&OvrRecordingBinding.HasConfiguredHotkey(OvrShortcutAction.Record))
            routes[DesktopShortcutRules.OvrRecord]=DesktopShortcutAction.Record;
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
        if(!editingDesktopShortcuts&&voiceHotkeyStarted&&IsHandleCreated) {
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
        DesktopShortcutRules.Write(next,selected);
        var old=DesktopShortcutRules.Read(settings);
        var requested=selected.Where((key,index)=>key!=Keys.None&&key!=old[index]).ToArray();
        var staged=new List<Keys>();
        foreach(var key in requested) {
            if(desktopKeys.ContainsKey(key)) continue;
            if(!ReserveDesktopKey(key)) {
                foreach(var temporary in staged) ReleaseDesktopKey(temporary);
                return ui.Get("desktopShortcutOccupied",DesktopShortcutRules.Display(key));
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
        if(voiceOutputSetupOpen||EditingAnyShortcut||resourcesDisposed) return true;
        switch(action) {
            case DesktopShortcutAction.Record:
                if(registered.Key!=DesktopShortcutRules.OvrRecord||!VrRecordingShortcut()) ToggleRecording();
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
        return DesktopShortcutRules.Display(DesktopShortcutRules.Read(settings)[(int)action]);
    }
    bool DesktopShortcutOccupied(DesktopShortcutAction action) {
        var key=DesktopShortcutRules.Read(settings)[(int)action];
        return desktopRoutes.ContainsKey(key)&&!desktopKeys.ContainsKey(key);
    }
}

internal static class DesktopShortcutRules {
    internal const Keys OvrRecord=Keys.Control|Keys.Alt|Keys.S;
    internal const Keys OpenSettings=Keys.Control|Keys.Oemcomma;
    internal const Keys TranslateNow=Keys.Control|Keys.Enter;
    internal static bool IsOvrReserved(Keys key) {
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
}
}
