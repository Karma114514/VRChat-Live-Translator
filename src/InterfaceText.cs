using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace VrLanguage {
internal sealed class InterfaceText {
    static readonly string[] supported={"en","zh-Hans","zh-Hant","ja","ko","es","pt-BR","ru","de","fr"};
    static readonly Dictionary<string,string[]> phrases=Load();
    readonly int column;
    readonly CultureInfo culture;

    public InterfaceText(string code) {
        column=Math.Max(0,Array.IndexOf(supported,code));
        culture=CultureInfo.GetCultureInfo(Code);
    }

    public string Code { get { return supported[column]; } }
    public static IEnumerable<string> Supported { get { return supported.Select(code=>code); } }
    internal string LanguageName(string code,string nativeName) {
        string[] labels;
        return phrases.TryGetValue("language."+code,out labels)?labels[column]:nativeName;
    }
    public string Get(string key,params object[] values) {
        string text=phrases[key][column];
        return values.Length==0?text:String.Format(culture,text,values);
    }

    static Dictionary<string,string[]> Load() {
        var result=new Dictionary<string,string[]>(StringComparer.Ordinal);
        using(var stream=typeof(InterfaceText).Assembly.GetManifestResourceStream("VRCTranslate.InterfaceText.tsv"))
        using(var reader=new StreamReader(stream,Encoding.UTF8)) {
            var header=reader.ReadLine();
            if(header!="key\t"+String.Join("\t",supported)) throw new FormatException("Unexpected interface language table columns.");
            string line;
            while((line=reader.ReadLine())!=null) {
                if(line.Length==0) continue;
                string[] fields=line.Split('\t');
                if(fields.Length!=supported.Length+1 || fields.Any(String.IsNullOrWhiteSpace))
                    throw new FormatException("Incomplete interface language row: "+fields[0]);
                result.Add(fields[0],fields.Skip(1).Select(value=>value.Replace("\\n","\n")).ToArray());
            }
        }
        return result;
    }
}
}
