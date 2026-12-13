using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VrLanguage {
internal sealed class GlossaryBatch {
    internal readonly string Label,Focus;
    internal readonly bool Catalog;
    internal GlossaryBatch(string label,string focus,bool catalog=false) {Label=label;Focus=focus;Catalog=catalog;}
}

internal static class GlossaryResearch {
    static readonly Regex deadlock=new Regex(@"(?<![a-z0-9_])deadlock(?![a-z0-9_])|死锁|死鎖|デッドロック",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool IsDeadlock(string text) {
        return !String.IsNullOrWhiteSpace(text)&&deadlock.IsMatch(text)&&
            (text.Trim().Equals("Deadlock",StringComparison.OrdinalIgnoreCase)||
                !Regex.IsMatch(text,@"database|SQL|thread|concurrency|operating system|数据库|資料庫|线程|執行緒|データベース|スレッド",RegexOptions.IgnoreCase));
    }
    internal static GlossaryBatch[] Plan(string topic,PairLanguage from,PairLanguage to) {
        if(IsDeadlock(topic)) {
            var list=new List<GlossaryBatch>();
            if(SteamLanguage(from)!=null&&SteamLanguage(to)!=null)
                list.Add(new GlossaryBatch("glossaryRoster","current selectable heroes",true));
            list.AddRange(new[]{
                new GlossaryBatch("glossaryNames","Valve Deadlock: current playable hero names where missing and evidenced hero nicknames"),
                new GlossaryBatch("glossaryActions","Valve Deadlock: frequently called-out abilities, movement, combos, parries and counters"),
                new GlossaryBatch("glossaryBuilds","Valve Deadlock: commonly discussed shop items, item shorthand and build effects"),
                new GlossaryBatch("glossaryObjectives","Valve Deadlock: map, lane objectives, economy, Soul Urn, Mid Boss and Rejuvenator"),
                new GlossaryBatch("glossaryStrategy","Valve Deadlock: teamfight, rotations, picks, laning and team tactics"),
                new GlossaryBatch("glossarySlang","Valve Deadlock: evidenced regional callouts, chat shorthand and community jargon")});
            return list.ToArray();
        }
        return new[]{new GlossaryBatch("glossaryNames","people, named entities and domain-specific objects in everyday use"),
            new GlossaryBatch("glossaryActions","common operations, processes and practical actions in everyday discussion"),
            new GlossaryBatch("glossaryObjectives","central concepts, roles, standards and outcomes people refer to often"),
            new GlossaryBatch("glossarySlang","abbreviations, community shorthand and look-alike words that can cause mistranslation")};
    }

    internal static string SteamLanguage(PairLanguage language) {
        switch(language.Code) {
            case "en":return "english"; case "ja":return "japanese";
            case "zh-Hans":return "schinese"; case "zh-Hant":return "tchinese";
            case "ko":return "koreana"; case "es":return "spanish";
            case "pt-BR":return "brazilian"; case "ru":return "russian";
            case "de":return "german"; case "fr":return "french";
            case "it":return "italian"; case "id":return "indonesian";
            case "vi":return "vietnamese"; case "th":return "thai";
            case "tr":return "turkish"; case "pl":return "polish";
            case "hu":return "hungarian"; default:return null;
        }
    }

    static readonly HashSet<string> ambiguousNames=new HashSet<string>(("Seven Haze Wraith Dynamo Ivy Calico Warden Lash Pocket "+
        "Mirage Paradox Shiv Viscous Drifter Graves Silver Apollo Billy Paige Victor Raven Fathom Magician Bebop Infernus").Split(' '),
        StringComparer.OrdinalIgnoreCase);
    const string rosterContext="Deadlock, hero, ult, lane, teamfight, build, souls, parry, 英雄, 技能, 大招, 对线, 對線, 团战, 團戰, 出装, 出裝, レーン, ウルト, キャラ, ビルド, パリィ";
    static string ContextFor(string localized) {
        return localized.Length<=1||ambiguousNames.Contains(localized)
            ?rosterContext:"";
    }
    internal static GlossaryTerm[] JoinHeroes(object[] fromRows,object[] toRows,PairLanguage from,PairLanguage to) {
        var target=SelectableHeroes(toRows).ToLookup(row=>Json.Str(row,"id"),StringComparer.Ordinal);
        var terms=new List<GlossaryTerm>();
        foreach(var row in SelectableHeroes(fromRows)) {
            string id=Json.Str(row,"id"),source=Json.Str(row,"name");
            var match=target[id].FirstOrDefault();
            if(match==null||!Regex.IsMatch(id,@"^[0-9]+$")) continue;
            string preferred=Json.Str(match,"name");
            var term=new GlossaryTerm {From=from.Code,To=to.Code,Source=source,Translation=preferred,
                FromContext=ContextFor(source),ToContext=ContextFor(preferred),ConceptId="deadlock:hero:"+id,
                Evidence="catalog",Reference="https://api.deadlock-api.com/v1/assets/heroes/"+id+"?language="+SteamLanguage(to)};
            if(term.Valid&&!terms.Any(item=>GlossaryTerm.SameSource(item,term))) terms.Add(term);
        }
        return terms.ToArray();
    }
    static IEnumerable<Dictionary<string,object>> SelectableHeroes(object[] rows) {
        return (rows??new object[0]).OfType<Dictionary<string,object>>().Where(row=>
            IsTrue(row,"player_selectable")&&!IsTrue(row,"disabled")&&!IsTrue(row,"prerelease_only"));
    }
    static bool IsTrue(Dictionary<string,object> row,string key) {
        object value;
        return row.TryGetValue(key,out value)&&true.Equals(value);
    }
}

public sealed partial class Api {
    internal async Task<GlossarySuggestions> ResearchGlossaryBatch(Settings settings,string topic,GlossaryBatch batch,
        PairLanguage from,PairLanguage to,string[] existing,InterfaceText ui,CancellationToken token) {
        if(!batch.Catalog) return await FindGlossaryTerms(settings,topic,from,to,ui,token,batch.Focus,existing).ConfigureAwait(false);
        var rows=await Task.WhenAll(ReadDeadlockHeroes(from,token),ReadDeadlockHeroes(to,token)).ConfigureAwait(false);
        var terms=GlossaryResearch.JoinHeroes(rows[0],rows[1],from,to);
        if(terms.Length==0) throw new InvalidOperationException(ui.Get("glossaryNoResults"));
        return new GlossarySuggestions {Terms=terms,UsedSearch=true};
    }
    async Task<object[]> ReadDeadlockHeroes(PairLanguage language,CancellationToken token) {
        string name=GlossaryResearch.SteamLanguage(language);
        using(var response=await http.GetAsync("https://api.deadlock-api.com/v1/assets/heroes?only_active=true&language="+name,
            HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)) {
            response.EnsureSuccessStatusCode();
            const int limit=8*1024*1024;
            try {
                using(CancelStreamingRead(response,token))
                using(var source=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var body=new MemoryStream()) {
                    var buffer=new byte[8192];
                    for(int read;(read=await source.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))!=0;) {
                        if(body.Length+read>limit) throw new InvalidDataException();
                        body.Write(buffer,0,read);
                    }
                    token.ThrowIfCancellationRequested();
                    return Json.Read<object[]>(Encoding.UTF8.GetString(body.GetBuffer(),0,(int)body.Length));
                }
            } catch(Exception) {
                token.ThrowIfCancellationRequested();
                throw;
            }
        }
    }
}
}
