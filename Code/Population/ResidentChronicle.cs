namespace CK3TabletopMod
{
    // Owner-thread scratch for text fields in ck3_dynasty_v1 and ck3_replay_rle.
    // Only the completed immutable string becomes part of a map. A nested
    // flush cannot see the outer buffer, even if it fails before publication.
    internal sealed class ResidentChronicle : System.IDisposable
    {
        [System.ThreadStatic] static char[] spare;
        readonly bool plainMinus=System.Globalization.NumberFormatInfo.CurrentInfo.NegativeSign=="-";
        char[] buffer;
        int length;

        internal ResidentChronicle()
        {
            buffer=spare??new char[8192];
            spare=null;
        }
        public void Dispose()
        {
            var b=buffer;
            buffer=null;
            if(b!=null && b.Length<=524288 && (spare==null || b.Length>spare.Length))
                spare=b;
        }
        void Reserve(int extra)
        {
            int need=checked(length+extra);
            if(need>buffer.Length)
                System.Array.Resize(ref buffer,System.Math.Max(need,buffer.Length<536870912 ? 2*buffer.Length : need));
        }
        internal ResidentChronicle Append(char c)
        {
            if(length==buffer.Length)Reserve(1);
            buffer[length++]=c;
            return this;
        }
        internal ResidentChronicle Append(long value)
        {
            if(value<0 && !plainMinus)return Append(value.ToString(System.Globalization.CultureInfo.CurrentCulture));
            if(buffer.Length-length<22)Reserve(22);
            length=ResidentDigits.Put(buffer,length,value);
            return this;
        }
        internal ResidentChronicle Append(string value)
        {
            if(!string.IsNullOrEmpty(value))
            {
                Reserve(value.Length);
                value.CopyTo(0,buffer,length,value.Length);
                length+=value.Length;
            }
            return this;
        }

        // Replace the three separators before trimming, as in the readers'
        // original companion writers. Avoid copying names on the common path.
        internal ResidentChronicle House(string s) { return Field(s,'\n','\r'); }
        internal ResidentChronicle Replay(string s) { return Field(s,'#',';'); }
        ResidentChronicle Field(string s,char a,char b)
        {
            if(string.IsNullOrEmpty(s))return this;
            int first=0,last=s.Length;
            while(first<last)
            {
                char c=s[first];
                if(c!='|' && c!=a && c!=b && !char.IsWhiteSpace(c))break;
                first++;
            }
            while(last>first)
            {
                char c=s[last-1];
                if(c!='|' && c!=a && c!=b && !char.IsWhiteSpace(c))break;
                last--;
            }
            Reserve(last-first);
            for(int i=first;i<last;i++)
            {
                char c=s[i];
                buffer[length++]=c=='|' || c==a || c==b ? ' ' : c;
            }
            return this;
        }
        internal ResidentChronicle Bytes(byte[] input)
        {
            if(input.Length==0)return this;
            int n=checked((int)(((long)input.Length+2)/3*4));
            Reserve(n);
            length+=System.Convert.ToBase64CharArray(input,0,input.Length,buffer,length);
            return this;
        }
        public override string ToString() { return new string(buffer,0,length); }
    }
}
