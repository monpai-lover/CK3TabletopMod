using System;
using System.Reflection;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        static bool primed;

        // On desktop Mono the first tribute update can take an entire frame
        // just compiling the mod's own methods. Prepare code during loading,
        // without invoking a tick or changing any political or random state.
        static int PrepareAnnual()
        {
            if (primed || !TabletopConfig.EnableInstitutions || Type.GetType("Mono.Runtime") == null)
                return 0;
            primed = true;
            int count = 0;
            count += PrepareCode(typeof(CK3TributarySystem),"YearlyTick","TryAutonomousDeJureVassalization",
                "TickAnnualTributesYearly","EvaluateYearlyFactionUltimatums","SyncAllVassalAlliances",
                "EvaluateVassalizationOffer","TryReclaimVassalLand","ReleaseExcessDomainAsVassals");
            count += PrepareCode(typeof(CK3InstitutionSystem),"AdvanceYear","IsRightfulDeJureLiege");
            count += PrepareCode(typeof(CK3UprisingEventSystem),"YearlyTick");
            count += PrepareCode(typeof(CK3GrandStrategyExtras),"YearlyTick");
            count += PrepareCode(typeof(CK3HistoryBookSystem),"SampleCurrentYear");
            count += PrepareCode(typeof(CK3DynastySystem),"YearlyTick");
            count += PrepareCode(typeof(CK3MapReplaySystem),"CaptureSnapshotNow");
            return count;
        }

        static bool savePrimed;

        // The first automatic save compiles CK3's serializers and discovers
        // contracts on Mono. Move that cold work to the large-world load.
        // Do not invoke save callbacks, materialize actors, or touch disk.
        static int PreparePersistence()
        {
            if (savePrimed || Compressed<50000 || !TabletopConfig.Current.PopulationFastSave ||
                Type.GetType("Mono.Runtime")==null) return 0;
            savePrimed=true;
            int count=0;
            try
            {
                var serializer=JsonHelper.writer;
                if (!StandardContract(serializer)) return 0;
                var resolver=serializer.ContractResolver;
                foreach (var type in new[] {
                    typeof(SavedMap),typeof(MapStats),typeof(MapMetaData),typeof(SaveCustomData),typeof(AutoList),
                    typeof(ActorData),typeof(BuildingData),typeof(FamilyData),typeof(ItemData),typeof(CityData),
                    typeof(CityResources),typeof(StorageBooks),typeof(CityStorageSlot),
                    typeof(ZoneData),typeof(LeaderEntry),typeof(CityEquipment),
                    typeof(KingdomData),typeof(ClanData),typeof(ArmyData),typeof(CultureData),typeof(ReligionData),
                    typeof(Slot<CityData>),typeof(HistorySlot),
                    typeof(Slot<KingdomData>),
                    typeof(Slot<ClanData>),
                    typeof(Slot<ArmyData>),
                    typeof(DiplomacyRelationData),typeof(Slot<DiplomacyRelationData>),
                    typeof(AllianceData),typeof(Slot<AllianceData>),
                    typeof(WarData),typeof(Slot<WarData>),
                    typeof(PlotData),typeof(Slot<PlotData>),
                    typeof(BookData),typeof(Slot<BookData>),
                    typeof(LanguageData),typeof(Slot<LanguageData>),
                    typeof(SubspeciesData),typeof(Slot<SubspeciesData>),
                    typeof(Slot<CultureData>),
                    typeof(Slot<ReligionData>),
                    typeof(Slot<BuildingData>),typeof(Slot<FamilyData>),typeof(Slot<ItemData>)
                }) resolver.ResolveContract(type);
                count+=PrepareCode(typeof(ResidentWorld),"TrySnapshot","CanSnapshot","BeforeSaving","Save","StageMetadata",
                    "SnapshotMetadata","NativeCountMethod");
                count+=PrepareCode(typeof(AutoScope),"CanStream","Write");
                // Include instance encoders and their generated worker
                // delegates. Resolve code once, without invoking callbacks or
                // holding native addresses outside the runtime.
                foreach(var type in new[] {
                    typeof(PreviousPreviews),typeof(ResidentPreviewRows<MapMetaData>),
                    typeof(ResidentPreview),typeof(ResidentGround),typeof(ResidentBuildingRows),typeof(ResidentSection),typeof(ResidentSaveCounts),
                    typeof(ResidentStatistics),typeof(ResidentSaveJob),typeof(AutoList),
                    typeof(FrameWriter),typeof(FrozenMap),typeof(SectionConverter),typeof(SavedVitals),typeof(ResidentHistoryStrings),
                    typeof(AutoConverter),typeof(ResidentIndex<Resident>.Presence)
                }) count+=PrepareCapture(type);
                count+=PrepareCode(typeof(ResidentDispatch),"RunCapture","ReleaseReaders");
                count+=ResidentSection.ActorPage.PrepareColumns();
                count+=ResidentWarmTables.Prepare(typeof(ResidentSection),new[] {
                    typeof(BuildingData),typeof(ItemData),typeof(FamilyData),typeof(CityData),typeof(KingdomData),
                    typeof(ClanData),typeof(ArmyData),typeof(CultureData),typeof(ReligionData),
                    typeof(DiplomacyRelationData),typeof(AllianceData),typeof(WarData),typeof(PlotData),
                    typeof(BookData),typeof(LanguageData),typeof(SubspeciesData)
                },ReadyToSave);
                if (TabletopConfig.EnableInstitutions)
                {
                    foreach (var type in new[] {
                        typeof(CK3InstitutionSystem),typeof(CK3PersonalDiplomacySystem),typeof(CK3UprisingEventSystem),
                        typeof(CK3WarSystem),typeof(CK3DecreeSystem),typeof(CK3CourtDramaSystem),
                        typeof(CK3GrandStrategyExtras),typeof(CK3HistoryBookSystem),typeof(CK3MapReplaySystem),
                        typeof(CK3NationWikiSystem),typeof(CK3KingdomArchive),typeof(CK3DynastySystem),
                        typeof(CK3WanguoMetaSystem),typeof(CK3NationalFlagSystem)
                    }) count+=PrepareCode(type,"FlushToMapStats");
                    count+=PrepareCode(typeof(CK3TributarySystem),"FlushWarKindsToMapStats","FlushTributesToMapStats");
                }
            }
            catch (Exception) { return count; } // optional, real save rechecks contracts
            return count;
        }

        static int PrepareCapture(Type type)
        {
            if(type.ContainsGenericParameters || type.Assembly!=typeof(ResidentWorld).Assembly) return 0;
            const BindingFlags all = BindingFlags.Public|BindingFlags.NonPublic;
            const BindingFlags local = all|BindingFlags.DeclaredOnly|BindingFlags.Instance;
            int count=0;
            foreach(var method in type.GetMethods(local|BindingFlags.Static))
                if(!method.IsAbstract && !method.ContainsGenericParameters &&
                    !method.IsSpecialName && ReadyToSave(method)) count++;
            foreach(var ctor in type.GetConstructors(local))
                if(ReadyToSave(ctor)) count++;
            foreach(var child in type.GetNestedTypes(all))
                if(!child.IsInterface && !child.IsEnum && !typeof(Delegate).IsAssignableFrom(child))
                    count+=PrepareCapture(child);
            return count;
        }

        static bool ReadyToSave(MethodBase method)
        {
            try
            {
                return method.GetMethodBody()!=null &&
                    method.MethodHandle.GetFunctionPointer()!=IntPtr.Zero;
            }
            catch(NotSupportedException) { return false; }
            catch(InvalidOperationException) { return false; }
            catch(MemberAccessException) { return false; }
        }

        static int PrepareCode(Type owner, params string[] names)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.DeclaredOnly |
                BindingFlags.NonPublic | BindingFlags.Public;
            int count = 0;
            foreach (var name in names)
            {
                try
                {
                    var method = owner.GetMethod(name,flags);
                    if (method == null || method.ContainsGenericParameters) continue;
                    // PrepareMethod is a no-op in WorldBox's Mono runtime.
                    // Request normal JIT compilation. Never store or call the address.
                    if (method.MethodHandle.GetFunctionPointer() != IntPtr.Zero) count++;
                }
                catch (AmbiguousMatchException) { }
                catch (NotSupportedException) { return count; }
                catch (InvalidOperationException) { }
                catch (MemberAccessException) { }
            }
            return count;
        }
    }
}
