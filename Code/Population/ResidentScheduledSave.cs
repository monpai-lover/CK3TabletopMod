using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        static ResidentSaveJob pendingSave;
        static FrozenMap pendingData;
        static ResidentPreview pendingPreview;
        static ResidentSaveJob.Writer saveWriter;

        internal static void ReleaseWriter()
        {
            ResidentPreview.Buffers.Clear();
            var old=saveWriter;
            saveWriter=null;
            old?.Dispose();
        }
        internal static int WaitingForDisk { get { return pendingSave == null ? 0 : 1; } }
        [ThreadStatic] static bool timerScope;
        internal static int PreparedReaders { get { return ResidentDispatch.ReadyReaders; } }

        static bool CanKeepReaders(bool completed)
        {
            return ResidentReaderLife.Keep(Enabled && Compressed>=50000 && ResidentDispatch.SameWidth,
                Config.autosaves,Config.parallel_jobs_updater,AutoSaveManager.lowMemory,
                completed,Config.worldLoading,CK3NativeEngine.IsActive,TabletopConfig.Current.PopulationFastSave);
        }

        // Do not delay a manual save, export, emergency save or explicit
        // AutoSaveManager.autoSave call. Only the original periodic tick.
        [HarmonyPatch(typeof(AutoSaveManager),nameof(AutoSaveManager.update))]
        internal static class SaveTimer
        {
            static void Prefix(out bool __state)
            {
                // Allocate just one sleeping helper per tick near a real
                // autosave. No world data is read and no timer is changed.
                // An interrupted countdown discards only these idle threads.
                if (!timerScope && !AutoScope.request)
                {
                    if(AutoSaveManager.lowMemory && (readyVitals!=null || RegisterBook.AvailablePages!=0 || RegisterBook.PendingPages!=0))
                    {
                        readyVitals=null;
                        RegisterBook.ConfigureReserve(0);
                    }
                    float left=AutoSaveManager._time;
                    if (left<=1.5f && Config.autosaves && !AutoSaveManager.lowMemory &&
                        Enabled && Compressed>=50000 && !Config.worldLoading &&
                        TabletopConfig.Current.PopulationFastSave)
                    {
                        if (left>0) ResidentDispatch.PrepareReader();
                    }
                    else if (ResidentDispatch.ReadyReaders>0 && !CanKeepReaders(ResidentDispatch.Sleeping))
                        ResidentDispatch.ReleaseReaders();
                    if(saveWriter!=null && pendingSave==null && !ResidentDispatch.Sleeping)ReleaseWriter();
                }
                __state = timerScope;
                timerScope = true;
            }

            static void Finalizer(bool __state) { timerScope = __state; }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            internal uint Size, Load;
            internal ulong Total, Available, Commit, FreeCommit, Virtual, FreeVirtual, Extended;
        }

        [DllImport("kernel32.dll", ExactSpelling=true)]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        static SavedVitals.Arena readyVitals;

        // Prepare at map load, never during a render tick. Retain at most
        // one bounded, reference-free array until the next world change.
        static void PrepareVitals()
        {
            readyVitals=null;
            RegisterBook.ConfigureReserve(0);
            if(Compressed<50000 || Registered>3000000 || IntPtr.Size!=8 ||
                Environment.OSVersion.Platform!=PlatformID.Win32NT ||
                !TabletopConfig.Current.PopulationFastSave)return;
            var memory=new MemoryStatus { Size=(uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            ulong need=131072UL+(ulong)Registered*336UL+(ulong)(Registered-Compressed)*2048UL;
            if(!GlobalMemoryStatusEx(ref memory) || memory.Available<=need+805306368UL ||
                memory.FreeCommit<=need+1342177280UL)return;
            // One extra 8192-person stripe for promotions, births and
            // incoming residents, still bounded by the snapshot limit.
            try
            {
                readyVitals=new SavedVitals.Arena(Math.Min(Registered+8192,3000000));
                // Collect at most one retired page for ten live ones.
                RegisterBook.ConfigureReserve(Compressed/(RegisterBook.Size*10));
            }
            catch (OutOfMemoryException) { readyVitals=null; RegisterBook.ConfigureReserve(0); }
        }

        static bool CanSnapshot(string folder)
        {
            if (!timerScope || Config.worldLoading || Config.disable_db || pendingSave != null ||
                Registered > 3000000 || Registered-Compressed > 100000 || IntPtr.Size != 8 ||
                Environment.OSVersion.Platform != PlatformID.Win32NT) return false;
            var target = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            var root = Path.GetFullPath(SaveManager.generateAutosavesPath()).TrimEnd(
                Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            if (!string.Equals(root,Path.GetDirectoryName(target),StringComparison.OrdinalIgnoreCase) ||
                !long.TryParse(Path.GetFileName(target),NumberStyles.None,CultureInfo.InvariantCulture,out _) ||
                Directory.Exists(target) || File.Exists(target)) return false;
            // Keep room for the native world, the packed copy and transient
            // encoder buffers. Other platforms retain the synchronous path.
            var memory = new MemoryStatus { Size=(uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            ulong estimate = (ulong)Registered*320UL + (ulong)(Registered-Compressed)*2048UL;
            return GlobalMemoryStatusEx(ref memory) && memory.Available > estimate+805306368UL &&
                memory.FreeCommit > estimate+1342177280UL;
        }

        // Only detach the final file I/O. Keep world time, mod list,
        // serializer and any third-party save hooks on the game thread.
        static string StageMetadata(MapMetaData data, string path)
        {
            bool native=ResidentGrid.Unmodified(typeof(SaveManager),nameof(SaveManager.saveMetaIn)) &&
                ResidentGrid.Unmodified(typeof(SaveManager),nameof(SaveManager.generateMetaPath));
            if (native)
            {
                foreach (var method in AccessTools.GetDeclaredMethods(typeof(Toolbox)))
                    if (method.Name=="WriteSafely" && Harmony.GetPatchInfo(method)?.Owners.Count>0)
                    { native=false; break; }
            }
            if (!native || !string.Equals(Path.GetFullPath(SaveManager.generateMetaPath(path)),
                Path.GetFullPath(Path.Combine(path,"map.meta")),StringComparison.OrdinalIgnoreCase))
            {
                SaveManager.saveMetaData(data,path);
                return null;
            }
            data.prepareForSave();
            string result=CK3KinRegister.SlimPreview.SerializeSnapshot(data);
            if (string.IsNullOrEmpty(result)) throw new InvalidDataException("Invalid map metadata");
            return result;
        }

        static bool NativeCountMethod(Type type,string name)
        {
            var method=AccessTools.Method(type,name,new[]{typeof(string)});
            return method!=null && method.DeclaringType!=null && method.DeclaringType.IsGenericType &&
                method.DeclaringType.GetGenericTypeDefinition()==typeof(AssetLibrary<>) &&
                (Harmony.GetPatchInfo(method)?.Owners.Count??0)==0;
        }

        static MapMetaData SnapshotMetadata(SavedMap map)
        {
            if (!(map.actors_data is AutoList) ||
                AssetManager.items?.GetType()!=typeof(ItemLibrary) ||
                AssetManager.buildings?.GetType()!=typeof(BuildingLibrary) ||
                !NativeCountMethod(typeof(BuildingLibrary),"get") ||
                !NativeCountMethod(typeof(BuildingLibrary),"has") ||
                !NativeCountMethod(typeof(ItemLibrary),"has") ||
                !ResidentGrid.Unmodified(typeof(LongExtension),nameof(LongExtension.hasValue)) ||
                !ResidentGrid.Unmodified(typeof(SavedMap),nameof(SavedMap.getMeta)))
                return map.getMeta();
            return ResidentSaveCounts.Read(map,AssetManager.buildings.dict,AssetManager.items.dict,
                ResidentDispatch.RunCapture);
        }

        static bool TrySnapshot(string folder)
        {
            ResidentSaveJob job = null;
            FrozenMap data = null;
            ResidentStatistics stats = null;
            try
            {
                if (!CanSnapshot(folder)) return false;
                job = new ResidentSaveJob(folder, ResidentDispatch.ReadyReaders>=3);
                var history=new ResidentHistoryStrings.Pending();
                var map = ResidentPreview.CaptureMap(out var preview,history,!AutoSaveManager.lowMemory);
                var list = map.actors_data as AutoList;
                if (list == null) throw new InvalidDataException("Expected auto roster");
                var metadata=SnapshotMetadata(map);
                job.WaitForStage();
                string path = job.Stage+Path.DirectorySeparatorChar;
                string meta=StageMetadata(metadata,path);
                stats = ResidentStatistics.Begin(path);
                if (stats == null) SaveManager.saveStatsIn(path);
                data = FrozenMap.Capture(map,list,history);
                history.Verify();
                stats?.WaitForCopy();
                if ((stats == null || !stats.PrivateCopy) && !job.Prepared(false,meta!=null))
                    throw new IOException("Could not stage native statistics and metadata");
                var writer=CanKeepReaders(true) ? saveWriter??(saveWriter=new ResidentSaveJob.Writer()) : null;
                job.Start(data.Encode,preview.Write,stats==null ? null : new Action(stats.CompleteFile),meta,writer);
                pendingSave = job;
                pendingData = data;
                pendingPreview = writer!=null && preview.SharedTerrain ? preview : null;
                return true;
            }
            catch (Exception e)
            {
                stats?.Finish();
                data?.Release();
                job?.Abandon();
                ReleaseWriter();
                Debug.LogWarning("[CK3 LOD] Continuing with a synchronous autosave: "+e);
                return false;
            }
        }

        static void PruneOrWait()
        {
            if (pendingSave == null) AutoSaveManager.checkClearSaves();
            else pendingSave.Prune = true;
        }

        internal static void FinishSnapshot(bool wait)
        {
            var job = pendingSave;
            if (job == null || !job.Finish(wait)) return;
            pendingSave = null;
            // Finish has joined the writer. Retain only the bounded, fully
            // overwritten RGBA buffer, never a texture, callback or game object.
            pendingPreview?.ReleasePixels(job.Error==null && !AutoSaveManager.lowMemory &&
                saveWriter!=null && ResidentDispatch.Sleeping);
            pendingPreview=null;
            // Also release if thumbnail generation failed before Encode.
            pendingData?.Release();
            pendingData = null;
            Config.scheduleGC("toJson");
            if (job.Error != null)
            {
                ResidentDispatch.ReleaseReaders();
                ReleaseWriter();
                Debug.LogError("[CK3 LOD] Background autosave failed: "+job.Error);
                WorldTip.showNow("Error saving Map! Check console for errors",false,"top");
                return;
            }
            if (!job.Prune) return;
            try { AutoSaveManager.checkClearSaves(); }
            catch (Exception e) { Debug.LogWarning("[CK3 LOD] Error while clearing saves: "+e); }
        }
    }
}
