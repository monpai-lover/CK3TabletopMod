using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CK3TabletopMod
{
    // Only the portable part of a pending case. The live partial declarations
    // bind each restored object to the new map, invalidating old UI callbacks.
    public sealed partial class CK3UprisingEventData
    {
        internal bool IntrigueFailed;
        public int Id;
        public long KingdomId;
        public long CityId;
        public string KingdomName;
        public string CityName;
        public string TitleZh;
        public string BodyZh;
        public string KindTag;
        public string LeaderName;
        public int UnrestScore;
        public int SpawnedYear;
    }

    public sealed partial class PendingFactionUltimatum
    {
        internal bool ArrestFailed;
        public long LiegeId;
        public string LiegeName;
        public int FactionType;
        public string FactionName;
        public long LeaderId;
        public string LeaderName;
        public List<long> MemberIds = new List<long>(8);
        public string DemandSummaryZh;
        public float PowerRatio;
        public int Year;
    }

    public sealed partial class WarUltimatum
    {
        public long SenderId;
        public long TargetId;
        public string SenderName;
        public string TargetName;
        public int CbKind;
        public long DemandCityId;
        public string DemandCityName;
        public int DemandGold;
        public int SentYear;
        public string DemandSummaryZh;
    }

    internal static class CK3CourtDispatches
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        private static bool Id(string text, out long id)
        {
            return long.TryParse(text, NumberStyles.None, Invariant, out id) && id > 0;
        }

        private static bool Number(string text, int max, out int n)
        {
            return int.TryParse(text, NumberStyles.None, Invariant, out n) && n <= max;
        }

        // The report is a historical quotation. A city's name, rebel leader or
        // previous ruler can change while the uprising is waiting for a decision.
        private static string Encode(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? string.Empty));
        }

        private static string Decode(string text)
        {
            return Utf8.GetString(Convert.FromBase64String(text));
        }

        internal static string Write(CK3UprisingEventData item)
        {
            return item == null ? string.Empty : string.Format(Invariant, "{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}",
                item.Id, item.KingdomId, item.CityId, item.UnrestScore, item.SpawnedYear, item.IntrigueFailed ? 1 : 0,
                Encode(item.KindTag), Encode(item.LeaderName), Encode(item.TitleZh), Encode(item.BodyZh));
        }

        internal static CK3UprisingEventData Uprising(string text, int now)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 65536) return null;
            string[] f = text.Split('|');
            var item = new CK3UprisingEventData();
            if (f.Length != 10 || !Number(f[0], int.MaxValue - 1, out item.Id) || item.Id == 0 ||
                !Id(f[1], out item.KingdomId) || !Id(f[2], out item.CityId) || !Number(f[3], 1000, out item.UnrestScore) ||
                !Number(f[4], now, out item.SpawnedYear) || !Number(f[5], 1, out int failed)) return null;
            item.IntrigueFailed = failed != 0;
            try
            {
                item.KindTag = Decode(f[6]);
                item.LeaderName = Decode(f[7]);
                item.TitleZh = Decode(f[8]);
                item.BodyZh = Decode(f[9]);
            }
            catch (FormatException) { return null; }
            catch (DecoderFallbackException) { return null; }
            return string.IsNullOrEmpty(item.TitleZh) || string.IsNullOrEmpty(item.BodyZh) ? null : item;
        }

        internal static string Write(PendingFactionUltimatum item)
        {
            if (item == null || item.MemberIds == null) return string.Empty;
            var output = new StringBuilder();
            output.AppendFormat(Invariant, "{0}|{1}|{2}|{3}|{4:R}|{5}", item.LiegeId, item.LeaderId,
                item.FactionType, item.Year, item.PowerRatio, item.ArrestFailed ? 1 : 0);
            foreach (long id in item.MemberIds) output.Append('|').Append(id.ToString(Invariant));
            return output.ToString();
        }

        internal static PendingFactionUltimatum Faction(string text, int now)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 1048576) return null;
            string[] f = text.Split('|');
            var item = new PendingFactionUltimatum();
            if (f.Length < 7 || !Id(f[0], out item.LiegeId) || !Id(f[1], out item.LeaderId) ||
                item.LiegeId == item.LeaderId || !Number(f[2], 3, out item.FactionType) ||
                !Number(f[3], now, out item.Year) || !float.TryParse(f[4], NumberStyles.Float, Invariant, out item.PowerRatio) ||
                !(item.PowerRatio >= 0 && item.PowerRatio <= 10000000) || !Number(f[5], 1, out int failed)) return null;
            item.ArrestFailed = failed != 0;
            var seen = new HashSet<long>();
            for (int i = 6; i < f.Length; i++)
            {
                if (!Id(f[i], out long id) || id == item.LiegeId || !seen.Add(id)) return null;
                item.MemberIds.Add(id);
            }
            return seen.Contains(item.LeaderId) ? item : null;
        }

        // Never re-run target selection on load. Exactly one existing demand
        // (subjugation, a named city, or forty gold) must be represented.
        internal static string Write(WarUltimatum item)
        {
            return item == null ? string.Empty : string.Format(Invariant, "{0}|{1}|{2}|{3}|{4}|{5}",
                item.SenderId, item.TargetId, item.CbKind, item.SentYear, item.DemandCityId, item.DemandGold);
        }

        internal static WarUltimatum Ultimatum(string text, int now)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 128) return null;
            string[] f = text.Split('|');
            var item = new WarUltimatum();
            if (f.Length != 6 || !Id(f[0], out item.SenderId) || !Id(f[1], out item.TargetId) ||
                item.SenderId == item.TargetId || !Number(f[2], 2, out item.CbKind) ||
                !Number(f[3], now, out item.SentYear) || !Number(f[5], 40, out item.DemandGold)) return null;
            if (f[4] == "-1") item.DemandCityId = -1;
            else if (!Id(f[4], out item.DemandCityId)) return null;
            if (item.CbKind == 2) return item.DemandCityId == -1 && item.DemandGold == 0 ? item : null;
            return item.DemandGold == (item.DemandCityId == -1 ? 40 : 0) ? item : null;
        }

        // Keep the expiry dates, not a fresh five-year term every time a
        // player loads a save. Ignore individual bad rows independently.
        internal static string WriteDelays(Dictionary<string, int> factions, Dictionary<long, int> grants, int now)
        {
            var result = new StringBuilder();
            foreach (var pair in factions)
                if (pair.Value > now) result.AppendFormat(Invariant, "{0}:{1}\n", pair.Key, pair.Value);
            foreach (var pair in grants)
                if (pair.Value > now) result.AppendFormat(Invariant, "{0}:{1}\n", pair.Key, pair.Value);
            return result.ToString();
        }

        internal static void ReadDelays(string text, int now, Dictionary<string, int> factions, Dictionary<long, int> grants)
        {
            factions.Clear();
            grants.Clear();
            if (string.IsNullOrEmpty(text) || text.Length > 1048576) return;
            foreach (string row in text.Split('\n'))
            {
                string[] f = row.Split(':');
                if ((f.Length != 2 && f.Length != 3) || !Id(f[0], out long id) ||
                    !Number(f[f.Length - 1], int.MaxValue, out int end) || end <= now) continue;
                if (f.Length == 2 && end - (long)now <= 5) grants[id] = end;
                if (f.Length == 3 && end - (long)now <= 8 && Number(f[1], 3, out int type))
                    factions[id + ":" + type] = end;
            }
        }
    }
}
