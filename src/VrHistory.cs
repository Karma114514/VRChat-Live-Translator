using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VrLanguage {
internal enum VrHistorySource { Reply, Listening, Screenshot }
internal enum HistoryCopyPart { Original, Translation, OriginalRomaji, TranslationRomaji }

internal sealed class VrHistoryEntry {
    internal readonly int Id;
    internal readonly VrHistorySource Source;
    internal readonly string Original,Translation;
    internal readonly string OriginalLanguage,TranslationLanguage;
    internal readonly int ListenGeneration,ListenNumber;
    internal readonly ListenSession.LineState ListenState;
    internal readonly int Speaker;
    internal readonly string SpeakerAlias;
    internal readonly VrCaptureResult Screenshot;
    internal readonly bool Favorite;
    internal readonly bool Sent;
    internal bool Verbatim;
    internal string Outgoing {get{return Verbatim?Original:Translation;}}
    internal readonly bool HistoryOnly;
    internal readonly string FavoriteFile;

    internal VrHistoryEntry(int id,VrHistorySource source,string original,string translation,
        int generation=0,int number=0,ListenSession.LineState state=ListenSession.LineState.Translated,int speaker=ListenSpeakers.Disabled,
        string alias="",VrCaptureResult screenshot=null,bool favorite=false,string favoriteFile=null,
        string originalLanguage="",string translationLanguage="",bool sent=false,bool historyOnly=false) {
        Id=id;Source=source;Original=original;Translation=translation;
        ListenGeneration=generation;ListenNumber=number;ListenState=state;Speaker=speaker;SpeakerAlias=alias;
        OriginalLanguage=originalLanguage??"";
        TranslationLanguage=translationLanguage??"";
        Screenshot=screenshot;Favorite=favorite;FavoriteFile=favoriteFile;Sent=sent;HistoryOnly=historyOnly;
    }
    internal VrHistoryEntry AsSent() {
        return new VrHistoryEntry(Id,Source,Original,Translation,originalLanguage:OriginalLanguage,
            translationLanguage:TranslationLanguage,sent:true){Verbatim=this.Verbatim};
    }
    internal VrHistoryEntry WithScreenshot(VrCaptureResult screenshot,bool favorite,string favoriteFile=null) {
        return new VrHistoryEntry(Id,Source,Original,Translation,ListenGeneration,ListenNumber,ListenState,
            Speaker,SpeakerAlias,screenshot,favorite,favoriteFile,OriginalLanguage,TranslationLanguage);
    }
    internal VrHistoryEntry WithListeningResult(string translation,ListenSession.LineState state,bool historyOnly=false) {
        return new VrHistoryEntry(Id,Source,Original,translation,ListenGeneration,ListenNumber,state,Speaker,SpeakerAlias,
            originalLanguage:OriginalLanguage,translationLanguage:TranslationLanguage,historyOnly:HistoryOnly||historyOnly);
    }
    internal VrHistoryEntry WithSpeaker(int speaker,string alias) {
        return new VrHistoryEntry(Id,Source,Original,Translation,ListenGeneration,ListenNumber,ListenState,speaker,alias,
            originalLanguage:OriginalLanguage,translationLanguage:TranslationLanguage,historyOnly:HistoryOnly);
    }
    internal string TranslationText(InterfaceText ui) {
        if(Source!=VrHistorySource.Listening||ListenState==ListenSession.LineState.Translated) return Translation;
        return ui.Get(ListenState==ListenSession.LineState.Pending?"listenTranslating":
            ListenState==ListenSession.LineState.Interrupted?"listenLineInterrupted":
            ListenState==ListenSession.LineState.Failed?"listenLineFailed":"listenLineUnavailable");
    }
    internal string ClipboardText() {
        return (Source==VrHistorySource.Listening&&ListenState!=ListenSession.LineState.Translated)||
            String.IsNullOrWhiteSpace(Translation)?Original:Original+Environment.NewLine+Environment.NewLine+Translation;
    }
    internal string CopyBody(HistoryCopyPart part) {
        if(part==HistoryCopyPart.Original||part==HistoryCopyPart.OriginalRomaji) return Original;
        return Source==VrHistorySource.Listening&&ListenState!=ListenSession.LineState.Translated?"":Translation;
    }
    internal bool HasJapanese(bool original) {
        string language=original?OriginalLanguage:TranslationLanguage;
        string value=CopyBody(original?HistoryCopyPart.Original:HistoryCopyPart.Translation);
        return Api.SupportsReading("ja",value)&&(language=="ja"||
            (language.Length==0||language=="auto")&&System.Text.RegularExpressions.Regex.IsMatch(value,@"[ぁ-ゖァ-ヺㇰ-ㇿ]"));
    }
    internal HistoryCopyPart? RomajiPart {
        get {
            if(HasJapanese(false)) return HistoryCopyPart.TranslationRomaji;
            return HasJapanese(true)?HistoryCopyPart.OriginalRomaji:(HistoryCopyPart?)null;
        }
    }
    internal string Caption(InterfaceText ui) {
        if(Source==VrHistorySource.Listening&&Speaker!=ListenSpeakers.Disabled) return ListenSpeakers.Caption(Speaker,ui,SpeakerAlias);
        return ui.Get(Source==VrHistorySource.Listening?"listenTitle":Source==VrHistorySource.Screenshot?"vrHistoryScreenshot":"vrHistoryReply");
    }
}

internal sealed class VrHistory {
    internal const int Limit=30;
    readonly List<VrHistoryEntry> entries=new List<VrHistoryEntry>(Limit);
    readonly string favorites;
    int nextId;
    internal int Revision {get;private set;}
    internal event Action Changed;
    internal IReadOnlyList<VrHistoryEntry> Entries {get {return entries;}}
    internal VrHistory(string favorites=null) {
        this.favorites=favorites;
        LoadFavorites();
    }

    internal int AddResult(string original,string translation,bool fromScreenshot,string originalLanguage="",string translationLanguage="") {
        if(string.IsNullOrWhiteSpace(original)||string.IsNullOrWhiteSpace(translation)) return 0;
        Add(new VrHistoryEntry(++nextId,fromScreenshot?VrHistorySource.Screenshot:VrHistorySource.Reply,original,translation,
            originalLanguage:originalLanguage,translationLanguage:translationLanguage));
        return nextId;
    }
    internal int AddScreenshot(VrCaptureResult result,string translationLanguage="") {
        Add(new VrHistoryEntry(++nextId,VrHistorySource.Screenshot,result.Original,result.Translation,screenshot:result,
            originalLanguage:result.Detected==null?result.Language:result.Detected.Code,
            translationLanguage:result.Target==null?translationLanguage:result.Target.Code));
        return nextId;
    }
    internal int AddOriginal(string text,string reference,string from,string to) {
        Add(new VrHistoryEntry(++nextId,VrHistorySource.Reply,text,reference,originalLanguage:from,
            translationLanguage:to){Verbatim=true});
        return nextId;
    }
    internal void UpdateReference(int id,string reference) {
        int index=entries.FindIndex(entry=>entry.Id==id&&entry.Verbatim);
        if(index<0)return;
        var e=entries[index];
        entries[index]=new VrHistoryEntry(id,e.Source,e.Original,reference,originalLanguage:e.OriginalLanguage,
            translationLanguage:e.TranslationLanguage,sent:e.Sent){Verbatim=true};
        NotifyChanged();
    }
    internal int AddUntranslatedReply(string original) {
        if(String.IsNullOrWhiteSpace(original))return 0;
        Add(new VrHistoryEntry(++nextId,VrHistorySource.Reply,original,""));
        return nextId;
    }
    internal void MarkSent(int id) {
        int index=entries.FindIndex(entry=>entry.Id==id&&entry.Source==VrHistorySource.Reply&&!entry.Sent);
        if(index<0)return;
        entries[index]=entries[index].AsSent();
        NotifyChanged();
    }
    internal bool IsFavorite(int id) {return entries.Exists(entry=>entry.Id==id&&entry.Favorite);}
    internal bool ToggleFavorite(int id) {
        int index=entries.FindIndex(entry=>entry.Id==id&&entry.Screenshot!=null);
        if(index<0) return false;
        var item=entries[index];
        if(!item.Favorite&&entries.FindAll(entry=>entry.Favorite).Count>=8) return false;
        string file=null;
        if(favorites!=null) {
            if(item.Favorite) File.Delete(item.FavoriteFile);
            else file=WriteFavorite(item);
        }
        entries.RemoveAt(index);
        int firstRecent=entries.FindIndex(entry=>!entry.Favorite);
        entries.Insert(item.Favorite&&firstRecent<0?entries.Count:item.Favorite?firstRecent:0,
            item.WithScreenshot(item.Screenshot,!item.Favorite,file));
        NotifyChanged();
        return true;
    }
    sealed class FavoriteImage {
        public string Image,Language,Other,OriginalLanguage,TranslationLanguage;
        public FavoriteRow[] Rows;
    }
    sealed class FavoriteRow {
        public string Original,Translation,Caption;
        public bool Other,Group;
        public int[] Box,InkBox;
    }
    string WriteFavorite(VrHistoryEntry entry) {
        var result=entry.Screenshot;
        Directory.CreateDirectory(favorites);
        string file=Path.Combine(favorites,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff",System.Globalization.CultureInfo.InvariantCulture)+
            "-"+Guid.NewGuid().ToString("N")+".json");
        var snapshot=new FavoriteImage {Image=Convert.ToBase64String(result.Png),Language=result.Language,Other=result.OtherHeader,
            OriginalLanguage=entry.OriginalLanguage,TranslationLanguage=entry.TranslationLanguage,
            Rows=result.Blocks.Select(block=>new FavoriteRow {Original=block.Original,Translation=block.Translation,Caption=block.Caption,
                Box=block.Box,InkBox=block.InkBox,Other=block.StartsOther,Group=block.StartsGroup}).ToArray()};
        try {
            File.WriteAllText(file+".pending",FavoriteSerializer().Serialize(snapshot));
            File.Move(file+".pending",file);
            return file;
        } finally {File.Delete(file+".pending");}
    }
    void LoadFavorites() {
        if(favorites==null) return;
        try {
            if(!Directory.Exists(favorites)) return;
            foreach(var file in Directory.EnumerateFiles(favorites,"*.json").OrderByDescending(name=>name,StringComparer.Ordinal)) {
                if(entries.Count==8) break;
                try {
                    long size=new FileInfo(file).Length;
                    if(size==0||size>56*1024*1024) continue;
                    var saved=FavoriteSerializer().Deserialize<FavoriteImage>(File.ReadAllText(file));
                    if(saved==null||saved.Image==null||saved.Language==null||saved.Rows==null||
                        saved.Rows.Length<1||saved.Rows.Length>180||saved.Rows.Any(row=>row==null||row.Original==null||row.Translation==null)) continue;
                    byte[] png=Convert.FromBase64String(saved.Image);
                    if(png.Length<24||png.Length>40*1024*1024) continue;
                    var rows=saved.Rows.Select(row=>new VrCaptureBlock(row.Original,row.Translation,row.Other,row.Group,row.Box,row.Caption,row.InkBox)).ToArray();
                    var result=new VrCaptureResult(rows,saved.Language,saved.Other??"",new VrCaptureInput(png,null));
                    entries.Add(new VrHistoryEntry(++nextId,VrHistorySource.Screenshot,result.Original,result.Translation,
                        screenshot:result,favorite:true,favoriteFile:file,originalLanguage:saved.OriginalLanguage,
                        translationLanguage:saved.TranslationLanguage));
                } catch(Exception ex) {
                    if(!(ex is IOException||ex is UnauthorizedAccessException||ex is InvalidOperationException||
                        ex is ArgumentException||ex is FormatException)) throw;
                }
            }
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    static System.Web.Script.Serialization.JavaScriptSerializer FavoriteSerializer() {
        return new System.Web.Script.Serialization.JavaScriptSerializer {MaxJsonLength=56*1024*1024};
    }
    internal void UpdateReply(int id,string translation) {
        int index=entries.FindIndex(item=>item.Id==id&&item.Source==VrHistorySource.Reply);
        if(index<0||entries[index].Translation==translation) return;
        var entry=entries[index];
        entries[index]=new VrHistoryEntry(entry.Id,entry.Source,entry.Original,translation,
            originalLanguage:entry.OriginalLanguage,translationLanguage:entry.TranslationLanguage);
        NotifyChanged();
    }
    internal void UpdateListening(int generation,ListenSession.Line line) {
        int index=entries.FindIndex(item=>item.Source==VrHistorySource.Listening&&
            item.ListenGeneration==generation&&item.ListenNumber==line.Number);
        if(index>=0) {
            var entry=entries[index];
            if(entry.ListenState==line.State&&entry.Translation==line.Translation) return;
            entries[index]=entry.WithListeningResult(line.Translation,line.State,line.HistoryOnly);
            NotifyChanged();
        } else if((line.State==ListenSession.LineState.Pending||line.Recovered)&&!string.IsNullOrWhiteSpace(line.Original)) {
            int newer=line.HistoryOnly?entries.FindLastIndex(item=>item.Source==VrHistorySource.Listening&&
                item.ListenGeneration==generation&&item.ListenNumber>line.Number):-1;
            Add(new VrHistoryEntry(++nextId,VrHistorySource.Listening,line.Original,line.Translation,generation,line.Number,line.State,
                line.Speaker,line.SpeakerAlias,originalLanguage:line.SourceLanguage,translationLanguage:line.Target==null?"":line.Target.Code,
                historyOnly:line.HistoryOnly),newer<0?-1:newer+1);
        }
    }
    internal void UpdateListeningSpeaker(int generation,int number,int speaker,string alias) {
        int index=entries.FindIndex(item=>item.Source==VrHistorySource.Listening&&item.ListenGeneration==generation&&item.ListenNumber==number);
        if(index<0||entries[index].Speaker==speaker&&entries[index].SpeakerAlias==alias) return;
        entries[index]=entries[index].WithSpeaker(speaker,alias);
        NotifyChanged();
    }
    internal void SetListeningAlias(int generation,int speaker,string alias) {
        bool changed=false;
        for(int i=0;i<entries.Count;i++) {
            var entry=entries[i];
            if(entry.Source!=VrHistorySource.Listening||entry.ListenGeneration!=generation||entry.Speaker!=speaker||
                entry.SpeakerAlias==alias) continue;
            entries[i]=entry.WithSpeaker(speaker,alias);changed=true;
        }
        if(changed) NotifyChanged();
    }
    internal void InterruptListening() {
        bool changed=false;
        for(int i=0;i<entries.Count;i++) {
            var item=entries[i];
            if(item.Source!=VrHistorySource.Listening||item.ListenState!=ListenSession.LineState.Pending) continue;
            entries[i]=item.WithListeningResult("",ListenSession.LineState.Interrupted);
            changed=true;
        }
        if(changed) NotifyChanged();
    }
    void Add(VrHistoryEntry entry,int index=-1) {
        if(index<0) index=entries.FindIndex(item=>!item.Favorite);
        if(index<0) index=entries.Count;
        if(index>=Limit) return;
        if(entries.Count==Limit) entries.RemoveAt(Limit-1);
        entries.Insert(index,entry);
        long imageBytes=0;
        for(int i=0;i<entries.Count;i++) {
            var screenshot=entries[i].Screenshot;
            if(screenshot==null||screenshot.Png==null) continue;
            imageBytes+=screenshot.Png.Length;
            if(imageBytes>64L*1024*1024&&!entries[i].Favorite&&entries[i]!=entry) {
                imageBytes-=screenshot.Png.Length;
                entries[i]=entries[i].WithScreenshot(null,false);
            }
        }
        NotifyChanged();
    }
    void NotifyChanged() {
        Revision++;
        if(Changed!=null) Changed();
    }
}
}
