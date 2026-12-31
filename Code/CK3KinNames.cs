using System;

namespace CK3TabletopMod
{
    // Apply only to a surname attested by the naming engine or a house.
    // Never parse an arbitrary person's name or a family's display caption.
    internal static class KinNames
    {
        internal const long Founder=-1,House=-2,FirstRecorded=-3,Legacy=-4;

        internal static string ResolveSpouseName(long previousId, string previousName, long id, string known)
        {
            if (!string.IsNullOrEmpty(known)) return known;
            return id == previousId ? previousName ?? string.Empty : string.Empty;
        }

        // CK3 tree labels use the attested house for both sexes. Never
        // split a personal name, translate a nickname or infer a parent's shi.
        internal static string TreeName(string saved,bool custom,string given,string xing,string shi)
        {
            if(custom || !Trusted(saved) || !Trusted(given) || !Trusted(shi) ||
                !Trusted(xing) || saved!=given+xing)return saved;
            return shi+given;
        }
        internal static bool Before(int style){return style==0 || style==4;}
        internal static bool Matches(string full,string surname,int style)
        {
            if(string.IsNullOrEmpty(surname) || string.IsNullOrEmpty(full) || full.Length<=surname.Length)return false;
            return Before(style)?full.StartsWith(surname,StringComparison.Ordinal):
                full.EndsWith("·"+surname,StringComparison.Ordinal);
        }
        internal static string Append(string given,string surname,int style)
        {
            if(string.IsNullOrEmpty(given) || string.IsNullOrEmpty(surname) || Matches(given,surname,style))return given;
            return Before(style)?surname+given:given+"·"+surname;
        }
        internal static bool Trusted(string value)
        {
            if(string.IsNullOrWhiteSpace(value) || value.Length>96 || value.IndexOf('#')>=0 ||
                value.StartsWith("unit_",StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("actor_",StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("family_",StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("clan_",StringComparison.OrdinalIgnoreCase))return false;
            if(Numbered(value,"居民") || Numbered(value,"人物") || Numbered(value,"家") ||
                Numbered(value,"家族") || Numbered(value,"氏族") || Numbered(value,"Resident") ||
                Numbered(value,"Family") || Numbered(value,"Clan"))return false;
            switch(value.Trim())
            {
                case "未具名":case "无名":case "无名世家":case "未记载":case "未知":
                case "Unknown":case "Unnamed":case "null":case "—":case "?":return false;
            }
            foreach(char c in value)if(char.IsLetter(c))return true;
            return false;
        }
        static bool Numbered(string value,string prefix)
        {
            if(!value.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return false;
            int i=prefix.Length;
            while(i<value.Length && char.IsWhiteSpace(value[i]))i++;
            if(i==value.Length)return false;
            for(;i<value.Length;i++)if(!char.IsDigit(value[i]))return false;
            return true;
        }
        // A place-prefixed clan is only evidence together with its recorded
        // founding city and founder. No suffix matching against a list of names.
        // null means an ordinary house. Empty means do not infer a surname.
        internal static string PlaceLine(string title,string city,string founder)
        {
            if(!Trusted(title) || !Trusted(city) || !title.StartsWith(city,StringComparison.Ordinal) ||
                !title.EndsWith("氏",StringComparison.Ordinal) || title.Length<=city.Length+1)return null;
            string sn=title.Substring(city.Length,title.Length-city.Length-1);
            return Trusted(sn) && Trusted(founder) && Matches(founder,sn,0)?sn:string.Empty;
        }
        internal static string Branch(string surname,int n)
        {
            return surname+"·"+n.ToString(System.Globalization.CultureInfo.InvariantCulture)+"支氏";
        }
        internal static string Strip(string title)
        {
            if(string.IsNullOrWhiteSpace(title))return string.Empty;
            var s=title.Trim();
            if(s.Length<=1)return s;
            int end=s.Length-1;
            if(s[end]!='氏' && s[end]!='族' && s[end]!='家' && s[end]!='门')return s;
            if(s[end]=='氏' && s[end-1]=='支')
            {
                int i=end-2;
                while(i>=0 && s[i]>='0' && s[i]<='9')i--;
                if(i>0 && i<end-2 && s[i]=='·')return s.Substring(0,i);
            }
            return s.Substring(0,end).Trim();
        }
    }
}
