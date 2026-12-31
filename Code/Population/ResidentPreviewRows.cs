using System;
using System.Collections.Generic;
using System.IO;

namespace CK3TabletopMod
{
    // Short-lived, single owner. Neither a date nor a file size is evidence
    // that an old preview is still correct. A changed file is an ordinary miss.
    internal sealed class ResidentPreviewRows<T> where T:class
    {
        // Existing territory histories fit in about 180-460 KiB per preview.
        // One per update, bounded across the whole countdown.
        const int Limit=2*1024*1024, MaxFile=512*1024;
        struct Item
        {
            internal byte[] Raw;
            internal T Meta;
            internal bool Staged;
        }

        readonly Dictionary<string,Item> rows=new Dictionary<string,Item>(StringComparer.Ordinal);
        readonly byte[] buffer=new byte[Chunk];
        int bytes;
        // The synchronous pass must still observe every edit, including
        // partial reads, misaligned offsets and replacements made within
        // one file-system timestamp. Compare full words in bounded scratch
        // space and finish the final 0..7 bytes with direct reads.
        const int Chunk=32768;
        readonly ulong[] left=new ulong[Chunk/8],right=new ulong[Chunk/8];
        internal bool EqualBytes(byte[] cached,int at,byte[] block,int count)
        {
            if(cached==null || block==null || (uint)count>Chunk || count>block.Length ||
                at<0 || at>cached.Length-count)return false;
            int stop=count&~7;
            if(stop>=64)
            {
                Buffer.BlockCopy(cached,at,left,0,stop);
                Buffer.BlockCopy(block,0,right,0,stop);
                for(int i=0,end=stop>>3;i<end;i++)
                    if(left[i]!=right[i])return false;
            }
            else stop=0;
            for(int i=stop;i<count;i++)
                if(block[i]!=cached[at+i])return false;
            return true;
        }


        // Numeric automatic slots usually hold the large uncompressed
        // world. Check its actual presence before asking for other formats.
        // A miss always uses the engine. No positive or negative state is
        // remembered across calls, including between staging and rotation.
        internal static bool HasWorld(string folder,Func<string,bool> stock)
        {
            return (Directory.Exists(folder) && File.Exists(folder+"map.wbax")) || stock(folder);
        }

        // The cache owns the byte stream. After the parser closes both
        // text readers, Fetch must still be able to verify the byte position.
        internal static StreamReader OpenText(Stream input)
        {
            return new StreamReader(input,System.Text.Encoding.UTF8,true,1024,true);
        }

        internal bool Fetch(string path, Func<Stream,T> read)
        {
            if(bytes>=Limit || rows.Count>=32 || rows.ContainsKey(path))return false;
            try
            {
                byte[] raw;
                using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    long size=f.Length;
                    if(size<=0 || size>MaxFile || size>Limit-bytes)return false;
                    raw=new byte[(int)size];
                    for(int at=0;at<raw.Length;)
                    {
                        int n=f.Read(raw,at,raw.Length-at);
                        if(n==0)return false;
                        at+=n;
                    }
                    if(f.ReadByte()!=-1)return false;
                }
                T row;
                using(var stream=new MemoryStream(raw,false))
                {
                    row=read(stream);
                    if(stream.Position!=stream.Length)return false;
                }
                if(row==null)return false;
                rows.Add(path,new Item{Raw=raw,Meta=row});
                bytes+=raw.Length;
                return true;
            }
            catch(Exception){return false;} // Leave errors and repairs to the normal save scan.
        }

        internal T Accept(string path) {return Read(path,false,false);}
        internal T Stage(string path) {return Read(path,false,true);}
        internal T Confirm(string path) {return Read(path,true,false);}

        // A successful first scan may lend its private, read-only result to
        // the rotation at the end of this save. Consume the ticket before
        // opening the file. A failed attempt never authorizes a later read.
        T Read(string path,bool rotation,bool stage)
        {
            if(!rows.TryGetValue(path,out var item) || item.Staged!=rotation)return null;
            rows.Remove(path);
            bytes-=item.Raw.Length;
            try
            {
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    var src=item.Raw;
                    if(stream.Length!=src.Length)return null;
                    for(int at=0;at<src.Length;)
                    {
                        int n=stream.Read(buffer,0,Math.Min(src.Length-at,buffer.Length));
                        if(n==0)return null;
                        if(!EqualBytes(src,at,buffer,n))return null;
                        at+=n;
                    }
                    if(stream.ReadByte()!=-1)return null;
                }
                if(stage)
                {
                    item.Staged=true;
                    rows.Add(path,item);
                    bytes+=item.Raw.Length;
                }
                return item.Meta;
            }
            catch(IOException){return null;}
            catch(UnauthorizedAccessException){return null;}
        }
    }
}
