using Microsoft.Win32;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VrLanguage {
internal enum OvrShortcutAction { Record, Listen, FullScreenshot, RegionScreenshot, CancelReply }

internal sealed class OvrRecordingBinding {
    const string Section="keyboardShortcuts";
    const string Misc="/actions/misc";
    const string SystemSet="/actions/system";
    static readonly string[] MacroSlots={"keyboardThree","keyboardTwo","keyboardOne"};
    static readonly string[] KeySlots={"keyPressMisc","keyPressSystem"};
    static readonly string[] Sequences={"^*s","^*G3","^*G4","G9","G5"};
    internal static readonly string[] ActionLabels={"recordTool","listenTitle","vrCaptureFull","vrCapturePartial","vrReplyCancel"};
    static bool UsesKeySlot(OvrShortcutAction action) {return action>=OvrShortcutAction.RegionScreenshot;}
    static readonly Regex LibraryPath=new Regex("\"path\"\\s*\"([^\"]+)\"");
    public static readonly string[] Buttons={"X","Y","A","B","L3","R3",
        "ovrLeftTrigger","ovrRightTrigger","ovrLeftGrip","ovrRightGrip","ovrLeftThumb","ovrRightThumb"};
    static readonly string[] ButtonPaths={"/user/hand/left/input/x","/user/hand/left/input/y","/user/hand/right/input/a",
        "/user/hand/right/input/b","/user/hand/left/input/joystick","/user/hand/right/input/joystick",
        "/user/hand/left/input/trigger","/user/hand/right/input/trigger","/user/hand/left/input/grip","/user/hand/right/input/grip",
        "/user/hand/left/input/thumbrest","/user/hand/right/input/thumbrest"};
    internal static readonly string[] Gestures={"double","click","single","long","held","touch","toggle","threshold",
        "north","east","south","west","center","chord"};
    static readonly Encoding Utf8=new UTF8Encoding(false,true);

    readonly string iniPath,bindFolder,startingUrl,sourcePath;
    readonly byte[] iniBytes,sourceBytes;
    readonly string nextIni,slot,path,variant,mode,sequence,targetSet;
    readonly OvrShortcutAction target;
    readonly Dictionary<string,ShortcutRecord> shortcuts;
    readonly string[] chord;
    readonly int threshold;
    readonly Dictionary<string,object> binding;
    readonly List<string> conflicts=new List<string>();
    public string ConflictDescription {get {return String.Join(", ",conflicts.Distinct());}}
    public bool IniChanged {get {return nextIni!=null;}}
    public bool BindingChanged {get;private set;}
    public string SlotName {get {return slot;}}
    internal static string ReceiptPath {get {return Path.Combine(BindingFolder,"last-change.json");}}

    internal static bool SupportsGesture(int button,string gesture) {
        if(button<0||button>=Buttons.Length) return false;
        if(button>=10) return gesture=="touch";
        if(gesture=="threshold") return button>=6;
        if(new[]{"north","east","south","west","center"}.Contains(gesture)) return button==4||button==5;
        return true;
    }
    public OvrRecordingBinding(string ovrIni,string outputFolder,string currentUrl,string inputProfile,int button,string gesture,
        int threshold=65,int[] partners=null,OvrShortcutAction target=OvrShortcutAction.Record) {
        if(button<0||button>=ButtonPaths.Length) throw new ArgumentOutOfRangeException("button");
        if(!Gestures.Contains(gesture)||!SupportsGesture(button,gesture)) throw new ArgumentOutOfRangeException("gesture");
        iniPath=ovrIni;bindFolder=outputFolder;startingUrl=currentUrl;sourcePath=inputProfile;
        this.target=target;
        sequence=Sequences[(int)target];
        path=ButtonPaths[button];
        mode=gesture=="toggle"?"toggle_button":gesture=="threshold"?"trigger":
            new[]{"north","east","south","west","center"}.Contains(gesture)?"dpad":"button";
        variant=gesture=="toggle"||gesture=="threshold"?"click":gesture;
        this.threshold=Math.Max(25,Math.Min(95,threshold));
        if(gesture=="chord") {
            var buttons=new[]{button}.Concat(partners??new int[0]).Distinct().ToArray();
            if(buttons.Length<2||buttons.Any(i=>i<0||i>=10)) throw new ArgumentException("Choose at least two different controller buttons.");
            chord=buttons.Select(i=>ButtonPaths[i]).OrderBy(p=>p,StringComparer.Ordinal).ToArray();
        }
        iniBytes=File.ReadAllBytes(iniPath);
        sourceBytes=File.ReadAllBytes(sourcePath);
        var previous=ProfileReceipt(bindFolder,currentUrl,sourcePath,sourceBytes);
        shortcuts=Records(previous);
        binding=Json.Read<Dictionary<string,object>>(Decode(sourceBytes));
        if(binding==null||Json.Str(binding,"app_key")!=VrRuntime.OvrApp||Json.Str(binding,"controller_type")!="oculus_touch")
            throw new InvalidOperationException("The active profile could not be verified as OVR Advanced Settings for Touch.");
        var actions=Json.Obj(binding["bindings"]);
        if(actions==null) throw new InvalidOperationException("The binding has an invalid structure.");
        var ini=Decode(iniBytes);
        var slots=UsesKeySlot(target)?KeySlots:MacroSlots;
        string placeholder=UsesKeySlot(target)?"F9":"^>m";
        slot=slots.FirstOrDefault(name=>IniValue(ini,name)==sequence) ?? slots.FirstOrDefault(name=>{
            string value=IniValue(ini,name);
            return (String.IsNullOrEmpty(value)||value==placeholder)&&!UsesOutput(actions,Output(name));
        });
        if(slot==null) throw new InvalidOperationException("No unused OVR keyboard slot is available for this action.");
        targetSet=ActionSet(slot);
        if(IniValue(ini,slot)!=sequence) nextIni=SetIniValue(ini,slot,sequence);
        ShortcutRecord earlier;
        bool alreadyOwned=shortcuts.TryGetValue(target.ToString(),out earlier)&&earlier!=null;
        bool same=alreadyOwned&&earlier.Path==path&&earlier.Variant==variant&&earlier.Slot==slot&&
            (earlier.Mode??"button")==mode&&earlier.Chord==ChordKey&&
            (gesture!="threshold"||earlier.Threshold==this.threshold);
        if(alreadyOwned&&!same) RemoveOwnedShortcut(actions,earlier);
        string output=Output(slot);
        int matches=0;
        foreach(var action in actions) {
            var actionSet=Json.Obj(action.Value);
            if(chord!=null) {
                foreach(var entry in Entries(actionSet,"chords")) {
                    if(!SameChord(entry,chord)) continue;
                    string existing=Json.Str(entry,"output");
                    if(Same(existing,output)&&action.Key==targetSet) matches++;
                    else if(existing.Length>0) conflicts.Add(ActionName(existing));
                }
                continue;
            }
            foreach(var source in Sources(actionSet).Where(s=>Same(Json.Str(s,"path"),path))) {
                string sourceMode=Json.Str(source,"mode");
                object raw;
                var inputs=source.TryGetValue("inputs",out raw)?Json.Obj(raw):null;
                if(inputs==null) continue;
                foreach(var input in inputs) {
                    string existing=Json.Str(Json.Obj(input.Value),"output");
                    bool sameMode=sourceMode==mode;
                    if(existing.Length==0||!Overlaps(sourceMode,input.Key)&&!(sameMode&&!MatchesParameters(source))) continue;
                    if(Same(existing,output)&&action.Key==targetSet&&sourceMode==mode&&input.Key==variant&&
                        MatchesParameters(source)) matches++;
                    else conflicts.Add(ActionName(existing));
                }
            }
        }
        BindingChanged=matches!=1||conflicts.Count!=0||alreadyOwned&&!same;
        if(BindingChanged) shortcuts[target.ToString()]=new ShortcutRecord {
            Path=path,Variant=variant,Slot=slot,Mode=mode,Chord=ChordKey,Threshold=this.threshold
        };
    }

    static string Decode(byte[] bytes) {return Utf8.GetString(bytes).TrimStart('\uFEFF');}
    static string ActionSet(string slot) {return slot=="keyPressSystem"?SystemSet:Misc;}
    static string Output(string name) {return ActionSet(name)+"/in/"+name.ToLowerInvariant();}
    static bool Same(string a,string b) {return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static string ActionName(string output) {return output.Substring(output.LastIndexOf('/')+1);}
    string ChordKey {get {return chord==null?null:String.Join("|",chord);}}
    static bool SameChord(Dictionary<string,object> entry,string[] chord) {
        var items=entry.ContainsKey("inputs")?entry["inputs"] as IList:null;
        if(items==null||items.Count!=chord.Length) return false;
        var paths=items.Cast<object>().Select(value=>value as IList).ToArray();
        return paths.All(item=>item!=null&&item.Count==2&&item[0] is string)&&
            paths.Select(item=>(string)item[0]).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase)
                .SequenceEqual(chord,StringComparer.OrdinalIgnoreCase);
    }
    static void RemoveOwnedShortcut(Dictionary<string,object> actions,ShortcutRecord owned) {
        object raw;
        var ownSet=actions.TryGetValue(ActionSet(owned.Slot),out raw)?Json.Obj(raw):null;
        if(ownSet==null) return;
        if(owned.Chord!=null) {
            var keep=Entries(ownSet,"chords").Where(entry=>!Same(Json.Str(entry,"output"),Output(owned.Slot))||
                !SameChord(entry,owned.Chord.Split('|'))).ToArray();
            ownSet["chords"]=keep;
            return;
        }
        foreach(var source in Sources(ownSet).Where(item=>Same(Json.Str(item,"path"),owned.Path)&&
            Json.Str(item,"mode")== (owned.Mode??"button"))) {
            var inputs=source.TryGetValue("inputs",out raw)?Json.Obj(raw):null;
            var assignment=inputs!=null&&inputs.TryGetValue(owned.Variant,out raw)?Json.Obj(raw):null;
            if(!Same(Json.Str(assignment,"output"),Output(owned.Slot))) continue;
            assignment.Remove("output");
            if(assignment.Count==0) inputs.Remove(owned.Variant);
        }
    }
    bool MatchesParameters(Dictionary<string,object> source) {
        object value;
        var parameters=source.TryGetValue("parameters",out value)?Json.Obj(value):null;
        if(mode=="dpad") {
            string sub=Json.Str(parameters,"sub_mode");
            return sub.Length==0||sub=="touch";
        }
        if(mode!="trigger") return true;
        double amount;
        return Double.TryParse(Json.Str(parameters,"click_activate_threshold"),
            System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out amount)&&Math.Abs(amount*100-threshold)<.01;
    }
    bool Overlaps(string sourceMode,string input) {
        if(input=="touch"||variant=="touch") return input==variant;
        if(mode=="dpad") return sourceMode.StartsWith("dpad",StringComparison.Ordinal)&&input==variant;
        if(sourceMode.StartsWith("dpad",StringComparison.Ordinal)) return false;
        if(input==variant) return true;
        return (input=="click"||input=="single"||input=="press")&&(variant=="click"||variant=="single");
    }
    static IEnumerable<Dictionary<string,object>> Sources(Dictionary<string,object> action) {return Entries(action,"sources");}
    static IEnumerable<Dictionary<string,object>> Entries(Dictionary<string,object> action,string key) {
        object items;
        if(action==null||!action.TryGetValue(key,out items)) yield break;
        var sources=items as IList;
        if(sources==null) throw new InvalidOperationException("The binding has an invalid "+key+" list.");
        foreach(var item in sources) {
            var mapped=Json.Obj(item);
            if(mapped==null) throw new InvalidOperationException("The binding contains an invalid source.");
            yield return mapped;
        }
    }
    static bool UsesOutput(Dictionary<string,object> actions,string output) {
        return actions.Values.SelectMany(action=>Entries(Json.Obj(action),"chords")).Any(entry=>Same(Json.Str(entry,"output"),output))||
            actions.Values.SelectMany(action=>Sources(Json.Obj(action))).Any(source=>{
            object raw;
            if(!source.TryGetValue("inputs",out raw)||Json.Obj(raw)==null) return false;
            return Json.Obj(raw).Values.Any(value=>Same(Json.Str(Json.Obj(value),"output"),output));
        });
    }
    internal string PatchedProfile() {
        if(conflicts.Count>0) throw new InvalidOperationException("This gesture is already assigned. Choose another gesture.");
        var copy=Json.Read<Dictionary<string,object>>(Json.Write(binding));
        var actions=Json.Obj(copy["bindings"]);
        object raw;
        if(!actions.TryGetValue(targetSet,out raw)) actions[targetSet]=raw=new Dictionary<string,object>();
        var misc=Json.Obj(raw);
        var miscSources=misc.TryGetValue("sources",out raw)?new ArrayList((ICollection)raw):new ArrayList();
        if(chord!=null) {
            var chords=misc.TryGetValue("chords",out raw)?new ArrayList((ICollection)raw):new ArrayList();
            foreach(string member in chord) {
                if(!Sources(misc).Any(source=>Same(Json.Str(source,"path"),member)&&Json.Str(source,"mode")=="button"))
                    miscSources.Add(NewSource(member,"button"));
            }
            chords.Add(new Dictionary<string,object>{{"inputs",chord.Select(member=>new[]{member,"click"}).ToArray()},{"output",Output(slot)}});
            misc["chords"]=chords;
        } else {
            // An existing mode can carry several gestures. Keep its parameters and add only the new input.
            var selected=Sources(misc).FirstOrDefault(source=>Same(Json.Str(source,"path"),path)&&
                Json.Str(source,"mode")==mode&&source.ContainsKey("inputs")&&Json.Obj(source["inputs"])!=null&&MatchesParameters(source));
            if(selected==null) {
                selected=NewSource(path,mode);
                miscSources.Add(selected);
                if(mode=="trigger") selected["parameters"]=new Dictionary<string,object>{
                    {"click_activate_threshold",(threshold/100.0).ToString(System.Globalization.CultureInfo.InvariantCulture)},
                    {"click_deactivate_threshold",((threshold-15)/100.0).ToString(System.Globalization.CultureInfo.InvariantCulture)}
                };
                if(mode=="dpad") selected["parameters"]=new Dictionary<string,object>{{"sub_mode","touch"}};
            }
            var inputs=Json.Obj(selected["inputs"]);
            var assignment=inputs.TryGetValue(variant,out raw)?Json.Obj(raw):null;
            if(assignment==null) inputs[variant]=assignment=new Dictionary<string,object>();
            assignment["output"]=Output(slot);
        }
        misc["sources"]=miscSources;
        copy["name"]="VRC Translate - controller shortcuts";
        return Json.Write(copy);
    }
    static Dictionary<string,object> NewSource(string path,string mode) {
        return new Dictionary<string,object>{{"path",path},{"mode",mode},{"parameters",new Dictionary<string,object>()},
            {"inputs",new Dictionary<string,object>()}};
    }
    internal static ShortcutRecord ReadSavedShortcut(OvrShortcutAction action) {
        try {
            var records=Records(File.Exists(ReceiptPath)?Json.Read<RestoreRecord>(File.ReadAllText(ReceiptPath)):null);
            ShortcutRecord match;
            return records.TryGetValue(action.ToString(),out match)?match:null;
        }
        catch(IOException) {return null;}
        catch(ArgumentException) {return null;}
        catch(InvalidOperationException) {return null;}
    }
    internal static string DescribeActiveRecordShortcut(string url,InterfaceText ui) {
        try {
            Uri uri;
            if(!Uri.TryCreate(url,UriKind.Absolute,out uri)||!uri.IsFile||
                !HasConfiguredHotkey(OvrShortcutAction.Record)||!File.Exists(uri.LocalPath)) return "";
            var receipt=ProfileReceipt(BindingFolder,url,uri.LocalPath,File.ReadAllBytes(uri.LocalPath));
            ShortcutRecord match;
            if(!Records(receipt).TryGetValue(OvrShortcutAction.Record.ToString(),out match)||match==null) return "";
            var paths=String.IsNullOrEmpty(match.Chord)?new[]{match.Path}:match.Chord.Split('|');
            var indexes=paths.Select(ButtonIndex).ToArray();
            if(indexes.Any(index=>index<0)) return "";
            string buttons=String.Join(" + ",indexes.Select(index=>index<6?Buttons[index]:ui.Get(Buttons[index])));
            if(match.Chord!=null) return buttons;
            if(match.Variant=="double") return buttons+" ×2";
            if(match.Variant=="click"||match.Variant=="single") return buttons;
            return Gestures.Contains(match.Variant)?buttons+" · "+ui.Get("ovrGesture_"+match.Variant):buttons;
        } catch(IOException) {return "";}
        catch(UnauthorizedAccessException) {return "";}
        catch(ArgumentException) {return "";}
        catch(InvalidOperationException) {return "";}
    }
    static Dictionary<string,ShortcutRecord> Records(RestoreRecord receipt) {
        if(receipt!=null&&receipt.Shortcuts!=null) return new Dictionary<string,ShortcutRecord>(receipt.Shortcuts);
        var records=new Dictionary<string,ShortcutRecord>();
        if(receipt!=null&&receipt.ProfileAfter!=null&&receipt.Slot!=null)
            records[OvrShortcutAction.Record.ToString()]=new ShortcutRecord {Path=receipt.Path,Variant=receipt.Variant,
                Slot=receipt.Slot,Mode=receipt.Mode,Chord=receipt.Chord,Threshold=receipt.Threshold};
        return records;
    }
    static RestoreRecord ProfileReceipt(string folder,string url,string path,byte[] data) {
        if(!String.Equals(Path.GetDirectoryName(path),Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase)||!File.Exists(path+".receipt")) return null;
        var receipt=Json.Read<RestoreRecord>(File.ReadAllText(path+".receipt"));
        return receipt!=null&&url==receipt.After&&receipt.ProfileAfter==Decode(data)?receipt:null;
    }
    internal static bool HasConfiguredHotkey(OvrShortcutAction action) {
        try {
            if(!File.Exists(OvrIniPath)) return false;
            string ini=Decode(File.ReadAllBytes(OvrIniPath));
            return (UsesKeySlot(action)?KeySlots:MacroSlots)
                .Any(name=>IniValue(ini,name)==Sequences[(int)action]);
        } catch(IOException) {return false;}
        catch(UnauthorizedAccessException) {return false;}
        catch(ArgumentException) {return false;}
        catch(InvalidOperationException) {return false;}
    }
    internal static int ButtonIndex(string path) {return Array.IndexOf(ButtonPaths,path);}
    static string IniValue(string ini,string key) {
        var match=IniKey(ini,key);
        return match.Success?match.Groups["value"].Value.Trim():null;
    }
    static Match IniSection(string ini) {
        var sections=Regex.Matches(ini,@"(?m)^\[keyboardShortcuts\][ \t]*\r?$(?:\n(?:(?!\[)[^\n]*(?:\n|$))*)?");
        if(sections.Count>1) throw new InvalidOperationException("OVR has duplicate keyboard shortcut sections.");
        return sections.Count==1?sections[0]:Match.Empty;
    }
    static Match IniKey(string ini,string key) {
        var section=IniSection(ini);
        if(!section.Success) return Match.Empty;
        var matches=Regex.Matches(section.Value,@"(?m)^[ \t]*"+key+@"[ \t]*=[ \t]*(?<value>[^\r\n]*)");
        if(matches.Count>1) throw new InvalidOperationException("OVR has duplicate entries for "+key+".");
        return matches.Count==1?matches[0]:Match.Empty;
    }
    internal static string SetIniValue(string ini,string key,string value) {
        var section=IniSection(ini);
        var entry=IniKey(ini,key);
        if(entry.Success) {
            var old=entry.Groups["value"];
            int at=section.Index+old.Index;
            return ini.Substring(0,at)+value+ini.Substring(at+old.Length);
        }
        string newline=ini.Contains("\r\n")?"\r\n":"\n";
        if(!section.Success) return ini+(ini.EndsWith("\n",StringComparison.Ordinal)||ini.Length==0?"":newline)+
            "["+Section+"]"+newline+key+"="+value+newline;
        int end=section.Index+section.Length;
        return ini.Substring(0,end)+(end>0&&ini[end-1]=='\n'?"":newline)+key+"="+value+newline+ini.Substring(end);
    }

    public string Apply(Func<string> current,Action<string> select,Func<bool> ovrRunning) {
        if(conflicts.Count>0) throw new InvalidOperationException("This gesture is already assigned. Choose another gesture.");
        if(current()!=startingUrl||!File.ReadAllBytes(iniPath).SequenceEqual(iniBytes)||!File.ReadAllBytes(sourcePath).SequenceEqual(sourceBytes))
            throw new IOException("The OVR configuration changed during setup. Reopen the setup and try again.");
        if(!BindingChanged&&!IniChanged) return null;
        if(IniChanged&&ovrRunning()) throw new IOException("Exit OVR Advanced Settings normally and retry so it cannot overwrite the edited shortcut.");
        Directory.CreateDirectory(bindFolder);
        string id=Guid.NewGuid().ToString("N");
        string backupIni=Path.Combine(bindFolder,id+".ini.backup");
        string profile=Path.Combine(bindFolder,id+".json");
        string url=new Uri(profile).AbsoluteUri;
        string receipt=Path.Combine(bindFolder,"last-change.json");
        var change=new RestoreRecord {Before=startingUrl,After=BindingChanged?url:startingUrl,
            IniBefore=IniChanged?Convert.ToBase64String(iniBytes):null,IniAfter=IniChanged?Convert.ToBase64String(EncodeIni(iniBytes,nextIni)):null,
            ProfileBefore=BindingChanged?Decode(sourceBytes):null,ProfileAfter=BindingChanged?PatchedProfile():null,
            Path=path,Variant=variant,Slot=slot,Mode=mode,Chord=ChordKey,Threshold=threshold,
            Sequence=sequence,Shortcuts=shortcuts};
        string oldReceipt=File.Exists(receipt)?File.ReadAllText(receipt):null;
        bool written=false,selected=false;
        try {
            if(IniChanged) File.WriteAllBytes(backupIni,iniBytes);
            if(BindingChanged) {
                File.WriteAllText(profile,change.ProfileAfter,Utf8);
                File.WriteAllText(profile+".receipt",Json.Write(change),Utf8);
            }
            Replace(receipt,Utf8.GetBytes(Json.Write(change)));
            if(IniChanged) {
                if(ovrRunning()||!File.ReadAllBytes(iniPath).SequenceEqual(iniBytes))
                    throw new IOException("OVR reopened or its settings changed during setup.");
                Replace(iniPath,Convert.FromBase64String(change.IniAfter));written=true;
            }
            if(BindingChanged) {
                if(current()!=startingUrl) throw new IOException("SteamVR selected another profile during setup.");
                selected=true;
                select(url);
            }
            return receipt;
        } catch {
            try {
                if(selected&&current()==url) select(startingUrl);
                if(written&&File.ReadAllBytes(iniPath).SequenceEqual(Convert.FromBase64String(change.IniAfter))) Replace(iniPath,iniBytes);
                if(oldReceipt==null) File.Delete(receipt);
                else Replace(receipt,Utf8.GetBytes(oldReceipt));
            } catch {
                throw new IOException("Setup could not confirm a rollback. Use Restore last change after OVR Advanced Settings exits.");
            }
            throw;
        }
    }
    static byte[] EncodeIni(byte[] original,string value) {
        var bytes=Utf8.GetBytes(value);
        if(original.Length>=3&&original[0]==0xef&&original[1]==0xbb&&original[2]==0xbf)
            return new byte[]{0xef,0xbb,0xbf}.Concat(bytes).ToArray();
        return bytes;
    }
    static byte[] UndoIni(RestoreRecord record,byte[] present) {
        var before=Convert.FromBase64String(record.IniBefore);
        var after=Convert.FromBase64String(record.IniAfter);
        if(present.SequenceEqual(after)) return before;
        string text=Decode(present);
        if(!MacroSlots.Concat(KeySlots).Contains(record.Slot)||IniValue(text,record.Slot)!=(record.Sequence??Sequences[0]))
            throw new IOException("The recorded shortcut was edited again. Automatic restore would overwrite that edit.");
        string previous=IniValue(Decode(before),record.Slot);
        if(previous!=null) return EncodeIni(present,SetIniValue(text,record.Slot,previous));
        var key=IniKey(text,record.Slot);
        int start=IniSection(text).Index+key.Index,end=start+key.Length;
        if(end<text.Length&&text[end]=='\r') end++;
        if(end<text.Length&&text[end]=='\n') end++;
        return EncodeIni(present,text.Remove(start,end-start));
    }
    static void Replace(string file,byte[] bytes) {
        string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllBytes(temporary,bytes);
            if(File.Exists(file)) File.Replace(temporary,file,null);
            else File.Move(temporary,file);
        } finally {if(File.Exists(temporary)) File.Delete(temporary);}
    }
    public class ShortcutRecord {
        public string Path,Variant,Slot;
        public string Mode,Chord;
        public int Threshold;
    }
    public sealed class RestoreRecord : ShortcutRecord {
        public string Before,After,IniBefore,IniAfter,Sequence,ProfileBefore,ProfileAfter;
        public Dictionary<string,ShortcutRecord> Shortcuts;
    }
    public static void Restore(string iniPath,string folder,Func<string> current,Action<string> select,Func<bool> running) {
        string receipt=Path.Combine(folder,"last-change.json");
        var record=Json.Read<RestoreRecord>(File.ReadAllText(receipt));
        bool changedIni=record.IniBefore!=null;
        string active=current();
        if(active!=record.After) throw new IOException("SteamVR selected another profile after setup. The active profile was left alone.");
        if(changedIni&&running()) throw new IOException("Exit OVR Advanced Settings normally, then retry restoring the shortcut.");
        var present=changedIni?File.ReadAllBytes(iniPath):null;
        var restored=changedIni?UndoIni(record,present):null;
        if(changedIni) {
            if(running()||!File.ReadAllBytes(iniPath).SequenceEqual(present))
                throw new IOException("OVR settings changed during restore. Please retry.");
            Replace(iniPath,restored);
        }
        try {
            if(current()!=active) throw new IOException("SteamVR changed its active profile during restore.");
            if(record.After!=record.Before) select(record.Before);
        }
        catch {
            if(record.After!=record.Before&&current()==record.Before) select(record.After);
            if(changedIni&&File.ReadAllBytes(iniPath).SequenceEqual(restored)) Replace(iniPath,present);
            throw;
        }
        Uri previous;
        if(Uri.TryCreate(record.Before,UriKind.Absolute,out previous)&&previous.IsFile&&File.Exists(previous.LocalPath)&&
            ProfileReceipt(folder,record.Before,previous.LocalPath,File.ReadAllBytes(previous.LocalPath))!=null)
            Replace(receipt,File.ReadAllBytes(previous.LocalPath+".receipt"));
        else File.Delete(receipt);
    }

    public static string OvrIniPath {
        get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"AdvancedSettings-Team","OVR Advanced Settings.ini");}
    }
    public static string BindingFolder {get {return Path.Combine(Settings.Folder,"ovr-bindings");}}
    public static string ProfilePath(string url,string runtimeFolder) {
        Uri parsed;
        var libraries=Libraries(runtimeFolder).ToArray();
        if(String.IsNullOrEmpty(url)) {
            var files=libraries.Select(root=>Path.Combine(root,"steamapps","common","OVR_AdvancedSettings",
                "default_action_manifests","ovras-team.advancedsettings_default_touch.json"));
            string match=files.FirstOrDefault(File.Exists);
            if(match!=null) return match;
        } else if(Uri.TryCreate(url,UriKind.Absolute,out parsed)) {
            if(parsed.IsFile&&!parsed.IsUnc&&File.Exists(parsed.LocalPath)) return parsed.LocalPath;
            if(parsed.Scheme=="vr-input-workshop"&&Regex.IsMatch(parsed.Host,@"^[0-9]{1,24}$")&&
                (parsed.AbsolutePath=="/"||parsed.AbsolutePath=="")) {
                foreach(string library in libraries) {
                    string folder=Path.Combine(library,"steamapps","workshop","content","250820",parsed.Host);
                    if(!Directory.Exists(folder)) continue;
                    var files=Directory.GetFiles(folder,"*_legacy.bin");
                    if(files.Length==1) return files[0];
                }
            }
        }
        throw new IOException("The active OVR profile was not found on disk. Open its SteamVR binding page to let Steam download it and retry.");
    }
    static IEnumerable<string> Libraries(string runtimeFolder) {
        string steam=null;
        using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")) if(key!=null) steam=key.GetValue("SteamPath") as string;
        string runtimeLibrary=Directory.GetParent(runtimeFolder).Parent.Parent.FullName;
        yield return runtimeLibrary;
        if(String.IsNullOrEmpty(steam)) yield break;
        yield return steam;
        string info=Path.Combine(steam,"steamapps","libraryfolders.vdf");
        if(File.Exists(info)) foreach(Match match in LibraryPath.Matches(File.ReadAllText(info)))
            yield return match.Groups[1].Value.Replace(@"\\",@"\");
    }
}
}
