using System;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    const int OvrHotkeyStart=120;
    static readonly Keys[] ovrKeys={Keys.F13,Keys.F14,Keys.F19,Keys.F15};
    static uint OvrModifiers(int index) {return index>=2?0x4000u:0x4003u;}
    readonly bool[] ovrHotkeys=new bool[ovrKeys.Length];
    IntPtr ovrWindow;
    bool showingOvrShortcut;

    void OpenControllerShortcuts() {
        showingOvrShortcut=true;
        try {VrOptions.EditWorkspaceShortcuts(ui,GetVrPanel(),this);}
        finally {showingOvrShortcut=false;}
    }
    void OpenOvrAdvancedShortcuts() {
        showingOvrShortcut=true;
        try {
            using(var dialog=new OvrShortcutWindow(ui,GetVrPanel(),()=>!settings.VrCaptureShortcutDisabled,
                SetVrCaptureShortcut,UpdateOvrHotkeys,CanReceiveOvrHotkey)) dialog.ShowDialog(this);
        } finally {
            showingOvrShortcut=false;
            UpdateOvrHotkeys();
            UpdateDesktopShortcuts();
        }
    }
    bool CanReceiveOvrHotkey(OvrShortcutAction action) {
        int index=(int)action-1;
        if(index<0||ovrHotkeys[index]) return true;
        IntPtr window=Handle;
        int id=OvrHotkeyStart+index;
        if(!RegisterHotKey(window,id,OvrModifiers(index),(uint)ovrKeys[index])) return false;
        UnregisterHotKey(window,id);
        return true;
    }
    void UpdateOvrHotkeys() {
        if(!voiceHotkeyStarted||!IsHandleCreated) return;
        ovrWindow=Handle;
        for(int i=0;i<ovrKeys.Length;i++) {
            bool wanted=OvrRecordingBinding.HasConfiguredHotkey((OvrShortcutAction)(i+1));
            if(wanted==ovrHotkeys[i]) continue;
            int id=OvrHotkeyStart+i;
            if(wanted) ovrHotkeys[i]=RegisterHotKey(ovrWindow,id,OvrModifiers(i),(uint)ovrKeys[i]);
            else {
                UnregisterHotKey(ovrWindow,id);
                ovrHotkeys[i]=false;
            }
        }
    }
    void ReleaseOvrHotkeys() {
        if(ovrWindow==IntPtr.Zero) return;
        for(int i=0;i<ovrKeys.Length;i++) if(ovrHotkeys[i]) {
            UnregisterHotKey(ovrWindow,OvrHotkeyStart+i);
            ovrHotkeys[i]=false;
        }
        ovrWindow=IntPtr.Zero;
    }
    bool DispatchOvrHotkey(int id) {
        int index=id-OvrHotkeyStart;
        if(index<0||index>=ovrHotkeys.Length||!ovrHotkeys[index]) return false;
        if(showingOvrShortcut||editingDesktopShortcuts||settingsOpen||resourcesDisposed) return true;
        if(index==0) ToggleVrListening();
        else if(index==3) CancelVrReply();
        else if(vrPanel!=null) vrPanel.TriggerScreenshotShortcut(index==2);
        return true;
    }
}
}
