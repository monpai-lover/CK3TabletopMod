using System;
using System.IO;
using System.Threading;

namespace CK3TabletopMod
{
    // Stage beside the autosaves directory. WorldBox removes directories
    // without readable metadata when it enumerates saves. The destination
    // must therefore appear only after the final file has been closed.
    internal sealed class ResidentSaveJob
    {
        static readonly string[] extras = { "map.meta", "map_stats.s3db", "preview.png", "preview_small.png" };
        readonly string destination;
        internal readonly string Stage;
        Thread thread;
        Writer shared;
        // A writer can serve consecutive snapshots of the same world. Keep
        // only the thread between saves. No queue or world data while idle.
        internal sealed class Writer : IDisposable
        {
            readonly object gate=new object();
            readonly Thread worker;
            bool stop,claimed;
            Action active;

            internal Writer()
            {
                worker=new Thread(Loop) { IsBackground=true, Name="CK3 resident autosave" };
                worker.Start();
            }

            internal bool Idle { get { lock(gate)return active==null && !claimed && !stop; } }

            internal void Start(Action work)
            {
                if(work==null)throw new ArgumentNullException(nameof(work));
                lock(gate)
                {
                    if(stop)throw new ObjectDisposedException(nameof(Writer));
                    if(claimed)throw new InvalidOperationException("Previous snapshot still owned");
                    claimed=true;
                    active=work;
                    Monitor.PulseAll(gate);
                }
            }

            // Never retain a completed closure in a stack frame that waits.
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            void Invoke() { active(); }

            void Loop()
            {
                for(;;)
                {
                    lock(gate)
                    {
                        while(active==null && !stop)Monitor.Wait(gate);
                        if(active==null)return;
                    }
                    try { Invoke(); }
                    finally
                    {
                        lock(gate)
                        {
                            active=null;
                            Monitor.PulseAll(gate);
                        }
                    }
                }
            }

            internal bool Finish(bool wait)
            {
                lock(gate)
                {
                    if(!claimed)throw new InvalidOperationException("Snapshot not started");
                    while(active!=null)
                    {
                        if(!wait)return false;
                        Monitor.Wait(gate);
                    }
                    claimed=false;
                    return true;
                }
            }

            public void Dispose()
            {
                if(Thread.CurrentThread==worker)throw new InvalidOperationException("Cannot join the current writer");
                lock(gate)
                {
                    stop=true;
                    Monitor.PulseAll(gate);
                }
                worker.Join();
            }
        }


        bool finished;
        Exception failure;
        internal Exception Error { get; private set; }
        internal bool Prune { get; set; }

        Thread preparing;
        Exception preparationError;

        internal ResidentSaveJob(string folder) : this(folder,false) { }

        // A scheduled save can create its private directory in parallel
        // with the read of the native map. No world object or serializer
        // is accessed from the directory thread.
        internal ResidentSaveJob(string folder,bool overlap)
        {
            destination = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            var parent = Directory.GetParent(destination);
            if (parent?.Parent == null || !parent.Exists ||
                Directory.Exists(destination) || File.Exists(destination))
                throw new IOException("Autosave destination is unavailable");
            Stage = Path.Combine(parent.Parent.FullName,".ck3-writing-"+Guid.NewGuid().ToString("N"));
            if(!overlap)
            {
                Directory.CreateDirectory(Stage);
                return;
            }
            var helper=new Thread(CreateStage) { IsBackground=true, Name="CK3 autosave directory" };
            helper.Start();
            preparing=helper;
        }

        void CreateStage()
        {
            try { Directory.CreateDirectory(Stage); }
            catch(Exception e) { preparationError=e; }
        }

        void JoinPreparation()
        {
            if(preparing==null)return;
            preparing.Join();
            preparing=null;
        }

        internal void WaitForStage()
        {
            JoinPreparation();
            if(preparationError!=null)
                throw new IOException("Unable to prepare autosave directory",preparationError);
        }

        internal bool Prepared(bool includePreviews = true, bool metadataPending = false)
        {
            foreach (string f in extras)
            {
                if (!includePreviews && (f == "preview.png" || f == "preview_small.png")) continue;
                if (!includePreviews && metadataPending && f=="map.meta") continue;
                var info = new FileInfo(Path.Combine(Stage,f));
                if (!info.Exists || info.Length <= 0) return false;
            }
            return true;
        }

        // New file in a brand new private stage. The directory itself is
        // published atomically once all five files have been validated.
        void WriteMetadata(string metadata)
        {
            if (string.IsNullOrEmpty(metadata)) throw new InvalidDataException("Empty metadata");
            using (var f=new FileStream(Path.Combine(Stage,"map.meta"),FileMode.CreateNew,
                FileAccess.Write,FileShare.None))
            {
                byte[] bytes=new System.Text.UTF8Encoding(false,true).GetBytes(metadata);
                f.Write(bytes,0,bytes.Length);
                f.Flush(true);
            }
        }

        internal void Start(Action<Stream> encode, Action<string> writePreviews = null,
            Action finishStatistics = null, string metadata = null, Writer writer = null)
        {
            if (thread != null || shared != null || finished || encode == null) throw new InvalidOperationException();
            WaitForStage();
            Action run = () =>
            {
                try
                {
                    // Rejoin a detached statistics writer before any early
                    // exit, including malformed preview or disk errors.
                    finishStatistics?.Invoke();
                    if (metadata!=null) WriteMetadata(metadata);
                    if (writePreviews != null)
                    {
                        if (!Prepared(false)) throw new InvalidDataException("Missing native metadata or statistics");
                        writePreviews(Stage);
                    }
                    if (!Prepared()) throw new InvalidDataException("Incomplete autosave metadata or previews");
                    using (var f = new FileStream(Path.Combine(Stage,"map.wbax"),FileMode.CreateNew,
                        FileAccess.Write,FileShare.None,131072,FileOptions.SequentialScan))
                    {
                        encode(f);
                        if (f.Position == 0) throw new InvalidDataException("Empty map");
                        f.Flush(true);
                    }
                }
                catch (Exception e) { failure = e; }
            };
            if(writer!=null)
            {
                writer.Start(run);
                shared=writer;
                return;
            }
            var background = new Thread(()=>run()) { IsBackground = true, Name = "CK3 resident autosave" };
            background.Start();
            thread = background;
        }

        // Only the game thread can publish a completed directory, prune old
        // versions or report errors. A world change and normal exit join too.
        internal bool Finish(bool wait)
        {
            if (finished) return true;
            if(shared!=null)
            {
                if(!shared.Finish(wait))return false;
                shared=null;
            }
            else
            {
                if(thread==null)throw new InvalidOperationException();
                if(!thread.Join(wait ? Timeout.Infinite : 0))return false;
            }
            thread = null;
            finished = true;
            try
            {
                if (failure != null) Error = failure;
                else if (!Prepared()) Error = new InvalidDataException("Incomplete autosave");
                else Directory.Move(Stage,destination);
            }
            catch (Exception e) { Error = e; }
            if (Error != null) Clean();
            return true;
        }

        internal void Abandon()
        {
            if (finished) return;
            if (thread != null || shared != null) throw new InvalidOperationException("Cannot abandon a running snapshot");
            JoinPreparation();
            finished = true;
            if(preparationError==null)Clean();
        }

        void Clean()
        {
            try
            {
                // Never remove a published directory, follow a substituted
                // directory link or recursively remove unknown content.
                if (!Directory.Exists(Stage) ||
                    (File.GetAttributes(Stage) & FileAttributes.ReparsePoint) != 0) return;
                foreach (var f in extras) File.Delete(Path.Combine(Stage,f));
                File.Delete(Path.Combine(Stage,"map.wbax"));
                Directory.Delete(Stage,false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
