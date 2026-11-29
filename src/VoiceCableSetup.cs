using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace VrLanguage {
internal static class VoiceCableSetup {
    const string DriverResource="VRCTranslate.VBCable.Pack46";
    const string DriverSha256="BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90";
    const string GameRegistryPath=@"Software\VRChat\VRChat";
    static readonly string[] MicKeys={"VRC_INPUT_MIC_DEVICE_NAME_VR_h2729556311","VRC_INPUT_MIC_DEVICE_NAME_Desktop_h2596021377"};
    static string DefaultsFile {get {return Path.Combine(Settings.Folder,"voice-cable-defaults.json");}}
    static string ResumeFile {get {return Path.Combine(Settings.Folder,"voice-cable-resume");}}
    static string GameBackupFile {get {return Path.Combine(Settings.Folder,"voice-vrchat-mic-backup.json");}}
    internal static bool HasGameBackup {get {return File.Exists(GameBackupFile);}}
    internal static bool ResumeReady {get {return File.Exists(ResumeFile)&&SelectRoute("")!=null;}}
    internal static void FinishSetup() {File.Delete(ResumeFile);}

    internal enum InstallResult {Ready, Restart, Cancelled, Failed, CloseGame}
    internal static ListenCapture.VoiceCableRoute SelectRoute(string preferred) {
        var routes=ListenCapture.VoiceRoutes();
        return routes.FirstOrDefault(route=>route.Playback.Id==preferred)??
            routes.FirstOrDefault(route=>route.Cable.Length==0)??routes.FirstOrDefault();
    }

    internal static bool DriverPackageMatches(Stream package) {
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(package)).Replace("-","")==DriverSha256;
    }

    // The installer can change Windows' defaults when its new endpoints first appear.
    internal static void RecoverInstallationDefaults() {
        if(!File.Exists(DefaultsFile)) return;
        var cable=ListenCapture.VoiceRoutes().FirstOrDefault(route=>route.Cable.Length==0);
        if(cable==null) return;
        var previous=Json.Read<string[]>(File.ReadAllText(DefaultsFile));
        ListenCapture.RestoreCableDefaults(previous,cable);
        File.Delete(DefaultsFile);
    }

    internal static bool TryRecoverInstallationDefaults() {
        try {RecoverInstallationDefaults();return true;}
        catch(Exception) {return false;}
    }

    internal static InstallResult Install() {
        if(SelectRoute("")!=null) return RecoverInstallResult();
        if(File.Exists(DefaultsFile)) return InstallResult.Restart;
        if(ListenCapture.FindVrChat()!=0) return InstallResult.CloseGame;
        var previous=ListenCapture.AudioDefaults();
        string folder=Path.Combine(Path.GetTempPath(),"VRCTranslate-VBCable-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            using(var package=typeof(VoiceCableSetup).Assembly.GetManifestResourceStream(DriverResource)) {
                if(package==null||!DriverPackageMatches(package)) return InstallResult.Failed;
                package.Position=0;
                using(var archive=new ZipArchive(package,ZipArchiveMode.Read)) {
                    foreach(var file in archive.Entries) {
                        if(file.FullName!=file.Name||String.IsNullOrEmpty(file.Name))
                            throw new InvalidDataException("Unexpected driver package entry.");
                        file.ExtractToFile(Path.Combine(folder,file.Name));
                    }
                }
            }
            Directory.CreateDirectory(Settings.Folder);
            using(var file=new FileStream(DefaultsFile,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(file,Encoding.UTF8)) writer.Write(Json.Write(previous));
            int code;
            try {
                var info=new ProcessStartInfo(Path.Combine(folder,"VBCABLE_Setup_x64.exe"),"-i -h") {
                    WorkingDirectory=folder,UseShellExecute=true,Verb="runas"
                };
                using(var installer=Process.Start(info)) {
                    if(installer==null) {File.Delete(DefaultsFile);return InstallResult.Failed;}
                    installer.WaitForExit();
                    code=installer.ExitCode;
                }
            } catch(Win32Exception error) {
                File.Delete(DefaultsFile);
                return error.NativeErrorCode==1223?InstallResult.Cancelled:InstallResult.Failed;
            }
            for(int i=0;i<24;i++) {
                if(ListenCapture.VoiceRoutes().Any(route=>route.Cable.Length==0))
                    return RecoverInstallResult();
                Thread.Sleep(500);
            }
            if(code==0||code==3010||code==1641) {
                File.WriteAllText(ResumeFile,"VB-CABLE");
                return InstallResult.Restart;
            }
            File.Delete(DefaultsFile);
            return InstallResult.Failed;
        } finally {
            try {Directory.Delete(folder,true);}
            catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
    }
    static InstallResult RecoverInstallResult() {
        return TryRecoverInstallationDefaults()?InstallResult.Ready:InstallResult.Failed;
    }

    static string[] ReadMicNames(RegistryKey key) {
        if(key==null) return null;
        var names=new string[MicKeys.Length];
        for(int i=0;i<names.Length;i++) {
            var raw=key.GetValue(MicKeys[i]);
            if(raw==null) continue;
            var value=raw as byte[];
            if(value==null) return null;
            names[i]=Encoding.UTF8.GetString(value).TrimEnd('\0');
        }
        return names;
    }
    internal static bool GameUsesCable(string capture) {
        using(var key=Registry.CurrentUser.OpenSubKey(GameRegistryPath)) {
            var names=ReadMicNames(key);
            return names!=null&&names.All(name=>name==capture);
        }
    }

    internal static InputDevice RecordingMic(Settings settings) {
        var devices=Recorder.Devices().Where(device=>VoiceSendRules.IsSafeAutomaticInput(device.Name)).ToArray();
        var selected=Recorder.FindDevice(devices,settings.DeviceId,settings.DeviceName);
        if(selected!=null) return selected;
        using(var key=Registry.CurrentUser.OpenSubKey(GameRegistryPath)) {
            var names=ReadMicNames(key)??new string[0];
            var defaults=ListenCapture.AudioDefaults();
            foreach(string name in names.Concat(new[]{ListenCapture.EndpointName(defaults[5]),ListenCapture.EndpointName(defaults[4])})) {
                if(!VoiceSendRules.IsSafeAutomaticInput(name)) continue;
                var matching=devices.Where(device=>device.Name==name||
                    (device.Name.Length==31&&name.StartsWith(device.Name,StringComparison.Ordinal))).ToArray();
                if(matching.Length==1) return matching[0];
            }
        }
        return devices.Length==1?devices[0]:null;
    }
    internal sealed class GameMicBackup {
        public string Applied {get;set;}
        public string[] Previous {get;set;}
    }
    internal static bool ConfigureGame(string capture) {
        if(GameUsesCable(capture)) return true;
        if(ListenCapture.FindVrChat()!=0) return false;
        using(var key=Registry.CurrentUser.OpenSubKey(GameRegistryPath,true)) {
            var names=ReadMicNames(key);
            if(names==null||ListenCapture.FindVrChat()!=0) return false;
            Directory.CreateDirectory(Settings.Folder);
            var backup=new GameMicBackup {Applied=capture,Previous=(string[])names.Clone()};
            if(File.Exists(GameBackupFile)) {
                var prior=Json.Read<GameMicBackup>(File.ReadAllText(GameBackupFile));
                for(int i=0;i<names.Length;i++)
                    if(names[i]==prior.Applied) backup.Previous[i]=prior.Previous[i];
            }
            SaveGameBackup(backup);
            WriteMicNames(key,new[]{capture,capture},names);
            return true;
        }
    }
    internal static bool UndoGame() {
        if(ListenCapture.FindVrChat()!=0) return false;
        if(!HasGameBackup) return true;
        var backup=Json.Read<GameMicBackup>(File.ReadAllText(GameBackupFile));
        using(var key=Registry.CurrentUser.OpenSubKey(GameRegistryPath,true)) {
            var names=ReadMicNames(key);
            if(names==null||ListenCapture.FindVrChat()!=0) return false;
            var restored=names.Select((name,i)=>name==backup.Applied?backup.Previous[i]:name).ToArray();
            WriteMicNames(key,restored,names);
        }
        File.Delete(GameBackupFile);
        return true;
    }
    static void SaveGameBackup(GameMicBackup backup) {
        var temporary=GameBackupFile+".tmp";
        File.WriteAllText(temporary,Json.Write(backup));
        if(File.Exists(GameBackupFile)) File.Replace(temporary,GameBackupFile,null);
        else File.Move(temporary,GameBackupFile);
    }
    static void WriteMicNames(RegistryKey key,string[] values,string[] before) {
        int written=0;
        try {
            for(;written<MicKeys.Length;written++)
                if(values[written]!=before[written]) WriteMicName(key,MicKeys[written],values[written]);
        } catch {
            for(int i=0;i<written;i++)
                if(values[i]!=before[i]) WriteMicName(key,MicKeys[i],before[i]);
            throw;
        }
    }
    static void WriteMicName(RegistryKey key,string name,string value) {
        if(value==null) key.DeleteValue(name,false);
        else key.SetValue(name,Encoding.UTF8.GetBytes(value+"\0"),RegistryValueKind.Binary);
    }
}
}
