using System;
using System.IO;
using System.Text;
using System.Threading;

namespace CK3TabletopMod
{
    // A terrain section is an array of integer rows (tile IDs or run
    // lengths). Keep one length per row, with -1 for null. Only plain
    // integers cross the thread boundary, never live arrays or Unity data.
    internal sealed class ResidentTerrain
    {
        // At most two one-MiB buffers may be retained across saves. Larger
        // and unusual maps keep the existing independent row-copy path.
        const int Limit=1<<18;
        static int[] first, second;
        readonly int rows;
        int[] values;

        ResidentTerrain(int count,int[] copy)
        {
            rows=count;
            values=copy;
        }

        static int[] Take(int count)
        {
            var a=Interlocked.Exchange(ref first,null);
            if(a!=null && a.Length>=count)return a;
            a=Interlocked.Exchange(ref second,null);
            if(a!=null && a.Length>=count)return a;
            return new int[(count+4095)&~4095];
        }

        internal static ResidentTerrain Copy(int[][] source)
        {
            int n=source.Length;
            if(n>Limit)return null;
            int size=n;
            for(int i=0;i<n;i++)
            {
                int length=source[i]?.Length??0;
                if(length>Limit-size)return null;
                size+=length;
            }
            var data=Take(size);
            int index=n;
            for(int i=0;i<n;i++)
            {
                var row=source[i];
                data[i]=row?.Length??-1;
                if(row==null || row.Length==0)continue;
                Array.Copy(row,0,data,index,row.Length);
                index+=row.Length;
            }
            return new ResidentTerrain(n,data);
        }

        // Json.NET's ordinary int[] representation uses only these ASCII
        // delimiters and invariant signed decimals. Complete an entire number
        // before flushing, including the scratch space used by ResidentDigits.
        internal void Write(Stream stream)
        {
            var data=Interlocked.Exchange(ref values,null);
            if(data==null)throw new InvalidOperationException("Terrain already written");
            try
            {
                var buffer=new char[8192];
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false,true),8192,true))
                {
                    int used=0,cursor=rows;
                    buffer[used++]='[';
                    for(int i=0;i<rows;i++)
                    {
                        if(used>buffer.Length-8){writer.Write(buffer,0,used);used=0;}
                        if(i!=0)buffer[used++]=',';
                        int length=data[i];
                        if(length<0)
                        {
                            buffer[used++]='n';buffer[used++]='u';
                            buffer[used++]='l';buffer[used++]='l';
                            continue;
                        }
                        buffer[used++]='[';
                        for(int j=0;j<length;j++)
                        {
                            if(used>buffer.Length-25){writer.Write(buffer,0,used);used=0;}
                            if(j!=0)buffer[used++]=',';
                            used=ResidentDigits.Put(buffer,used,data[cursor++]);
                        }
                        buffer[used++]=']';
                    }
                    buffer[used++]=']';
                    writer.Write(buffer,0,used);
                }
            }
            finally
            {
                if(Interlocked.CompareExchange(ref first,data,null)!=null)
                    Interlocked.CompareExchange(ref second,data,null);
            }
        }
    }
}
