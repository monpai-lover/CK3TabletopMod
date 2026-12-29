using System;
using System.IO;

namespace CK3TabletopMod
{
    // Called only for a detached string with Json.NET's default escape mode.
    // Validate the whole value before emitting a quote. Non-ASCII and escaped
    // strings keep the ordinary JSON path. No reference to the world is kept.
    internal static class ResidentLiteral
    {
        [ThreadStatic] static byte[] buffer;
        internal static bool TryWrite(Stream stream,string text)
        {
            if(text==null)return false;
            for(int i=0;i<text.Length;i++)
            {
                char ch=text[i];
                if(ch<32 || ch>126 || ch=='"' || ch=='\\')return false;
            }
            var bytes=buffer??(buffer=new byte[16384]);
            bytes[0]=34;
            int used=1;
            for(int i=0;i<text.Length;i++)
            {
                bytes[used++]=(byte)text[i];
                if(used==bytes.Length)
                {
                    stream.Write(bytes,0,used);
                    used=0;
                }
            }
            bytes[used++]=34;
            stream.Write(bytes,0,used);
            return true;
        }
    }
}
