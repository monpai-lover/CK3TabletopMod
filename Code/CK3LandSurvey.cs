using System;

namespace CK3TabletopMod
{
    public static partial class CK3InstitutionSystem
    {
        internal sealed class LandSurvey
        {
            private readonly MapStats origin = World.world.map_stats;
            private readonly ushort[] source = _zoneCounty;
            internal readonly int Year = Date.getCurrentYear();
            internal readonly bool LowerOnly;
            internal readonly int ClaimsKept, ClaimsLost;
            internal readonly CK3DeJureForecast Forecast;
            internal readonly CK3DeJureRegister Proposed;
            internal readonly CK3DeJureContinuity Matches;

            internal LandSurvey(CK3DeJureRegister old, CK3DeJureRegister proposed, bool lowerOnly)
            {
                Proposed = proposed;
                LowerOnly = lowerOnly;
                Matches = CK3DeJureContinuity.Match(old, proposed);
                CK3PersonalDiplomacySystem.ForecastClaims(Matches, Year, out ClaimsKept, out ClaimsLost);
                // A county's successor can exclude the actual historical seat.
                // Resolve its geographic name on the detached preview as well.
                var sites = ReadHistoricalSites();
                if (sites != null)
                {
                    sites.LearnStyles(old);
                    sites.Apply(proposed);
                }
                AssignSurveyNames(proposed);
                Forecast = new CK3DeJureForecast(old, proposed, Matches.NewIndex, Matches.ManualSuccessor);
            }

            internal bool SameMap()
            {
                return EditableNow() && ReferenceEquals(World.world.map_stats, origin) &&
                    ReferenceEquals(_zoneCounty, source);
            }
        }

        internal static LandSurvey SurveyMap(out string reason, bool lowerOnly = false)
        {
            reason = L("请先回到当前地图，开启桌面和制度系统。", "Return to a live world with institutions enabled.");
            if (!EditableNow() || _zoneCounty == null) return null;
            var current = CurrentRegister();
            CK3DeJureRegister proposed;
            if (lowerOnly)
            {
                var terrain = CK3LandReader.Capture(World.world.zone_calculator, current.Width, current.Height);
                proposed = CK3DeJureGenerator.WithinDuchies(current, terrain, MapBox.current_world_seed_id);
            }
            else if (!BuildRegister(World.world.zone_calculator, out proposed)) proposed = null;
            if (proposed == null)
            {
                reason = L("未能形成完整的六级法理。原图未动。", "Survey incomplete. Your map is unchanged.");
                return null;
            }
            reason = string.Empty;
            return new LandSurvey(current, proposed, lowerOnly);
        }

        internal static bool ApproveSurvey(LandSurvey shown, out LandSurvey replacement, out string message)
        {
            replacement = null;
            message = L("地界或地图已更换，请重新勘测。", "The map changed. Start a new survey.");
            if (shown == null || !shown.SameMap()) return false;
            // Even a paused world can be terraformed, renamed or edited. Validate
            // against the actual new survey and commit only its current state.
            LandSurvey fresh = SurveyMap(out message, shown.LowerOnly);
            if (fresh == null) return false;
            if (shown.Year != fresh.Year || shown.ClaimsKept != fresh.ClaimsKept || shown.ClaimsLost != fresh.ClaimsLost
                || !shown.Forecast.SameManualNames(fresh.Forecast)
                || !CK3DeJureForecast.SameDesign(shown.Proposed, fresh.Proposed))
            {
                replacement = fresh;
                message = L("年份、地形、宣称或头衔有变。请核对新图。", "The survey changed. Review the updated map.");
                return false;
            }
            if (!fresh.Forecast.Changed)
            {
                message = L("原图与勘测相同，已保留修界记录。", "No border changes. Undo history kept.");
                return false;
            }
            PublishSurvey(fresh);
            message = fresh.LowerOnly
                ? L("伯侯两级已重算，原公国以上地界未动。", "Redrew the two lower tiers. Duchies and above are unchanged.")
                : L("六级法理已重算。城邑实际归属未改。", "Updated all six tiers. City ownership is unchanged.");
            return true;
        }

        private static void PublishSurvey(LandSurvey survey)
        {
            CK3PersonalDiplomacySystem.RebindClaims(survey.Matches);
            RebindPrimaries(survey.Matches);
            PublishRegister(survey.Proposed);
            ClearBorderHistory();
            RefreshEditedMap(afterClaims: ValidateRebuiltPrimaries);
        }
    }
}
