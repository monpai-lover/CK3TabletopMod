using System;
using System.IO;
using System.Threading;
using db;
using HarmonyLib;

namespace CK3TabletopMod
{
    // Only valid in a fresh, private staging directory. The game thread
    // drains the history queue, then waits until the worker owns its
    // private snapshot. For older or very large databases it still waits
    // for the full operation before simulation can resume.
    internal sealed class ResidentStatistics
    {
        readonly string target;
        readonly Thread thread;
        internal Exception Error { get; private set; }
        SQLite.SQLiteConnectionWithLock database;
        ManualResetEventSlim captured=new ManualResetEventSlim(false);
        internal bool PrivateCopy { get; private set; }
        internal bool Direct { get; private set; }

        ResidentStatistics(string path)
        {
            target = path;
            database = DBManager.getSyncConnection();
            thread = new Thread(Write) { IsBackground=true, Name="CK3 statistics snapshot" };
        }

        static bool Unmodified(Type type,string name)
        {
            var method = AccessTools.Method(type,name);
            if (method == null) return false;
            var patches = Harmony.GetPatchInfo(method);
            return patches == null || patches.Owners.Count == 0;
        }

        internal static ResidentStatistics Begin(string folder)
        {
            if (Config.disable_db || Config.worldLoading ||
                !Unmodified(typeof(DBManager),"openDB") ||
                !Unmodified(typeof(DBManager),"getSyncConnection") ||
                !Unmodified(typeof(DBManager),"vacuum") ||
                !Unmodified(typeof(DBManager),"backupTo") ||
                !Unmodified(typeof(DBManager),"saveToPath") ||
                !Unmodified(typeof(DBInserter),"executeCommands") ||
                !Unmodified(typeof(SaveManager),"generateStatsPath")) return null;
            var connection = AccessTools.Field(typeof(DBManager),"_dbconn");
            if (connection == null || connection.GetValue(null) == null) return null;
            string path = SaveManager.generateStatsPath(folder);
            if (File.Exists(path) || File.Exists(path+".bak")) return null;
            DBInserter.executeCommands();
            if (Config.disable_db || connection.GetValue(null) == null) return null;
            var result = new ResidentStatistics(path);
            result.thread.Start();
            return result;
        }

        // Snapshot the database through SQLite's own online backup API.
        // Both endpoints stay locked or private until sqlite3_backup_finish.
        // Never copy the live database file or a partial WAL by hand.
        bool CopyTo(SQLite.SQLiteConnection copy)
        {
            using(database.Lock())
            {
                if (database.LibVersionNumber<3027000) return false;
                long pages=database.ExecuteScalar<long>("PRAGMA page_count");
                long size=database.ExecuteScalar<long>("PRAGMA page_size");
                if (size<=0 || pages<=0 || pages>(64L<<20)/size) return false;
                IntPtr handle=SQLite.SQLite3.BackupInit(copy.Handle,"main",database.Handle,"main");
                if (handle==IntPtr.Zero) return false;
                SQLite.SQLite3.Result step,finish;
                try { step=SQLite.SQLite3.BackupStep(handle,-1); }
                finally { finish=SQLite.SQLite3.BackupFinish(handle); }
                return step==SQLite.SQLite3.Result.Done && finish==SQLite.SQLite3.Result.OK;
            }
        }

        void Write()
        {
            try
            {
                using (var snapshot=new SQLite.SQLiteConnection(":memory:",
                    SQLite.SQLiteOpenFlags.ReadWrite|SQLite.SQLiteOpenFlags.Create|SQLite.SQLiteOpenFlags.PrivateCache,true))
                {
                    if (CopyTo(snapshot))
                    {
                        // Release the simulation once the source connection is
                        // no longer reachable. Disk I/O only reads our copy.
                        database=null;
                        PrivateCopy=true;
                        captured.Set();
                        snapshot.Execute("VACUUM INTO ?",target);
                        Direct=true;
                    }
                    else if (database.LibVersionNumber>=3027000)
                    {
                        using (database.Lock()) database.Execute("VACUUM INTO ?",target);
                        Direct=true;
                    }
                    else
                    {
                        DBManager.vacuum();
                        DBManager.backupTo(target);
                    }
                }
                using (var stream=new FileStream(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                    stream.Flush(true);
            }
            catch (Exception e) { Error=e; }
            finally { database=null; captured.Set(); }
        }

        internal void WaitForCopy()
        {
            captured.Wait();
            if (Error!=null) throw new IOException("Could not copy statistics",Error);
        }

        internal void CompleteFile()
        {
            if (!Finish()) throw new IOException("Could not stage statistics",Error);
        }

        internal bool Finish()
        {
            thread.Join();
            Interlocked.Exchange(ref captured,null)?.Dispose();
            return Error==null && File.Exists(target) && new FileInfo(target).Length>0;
        }
    }
}
