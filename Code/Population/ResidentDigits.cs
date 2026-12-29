namespace CK3TabletopMod
{
    // Most fields are one or two decimal digits. Write these in place, then
    // consume larger IDs in pairs. The caller reserves 22 characters.
    internal static class ResidentDigits
    {
        const string pairs =
            "0001020304050607080910111213141516171819" +
            "2021222324252627282930313233343536373839" +
            "4041424344454647484950515253545556575859" +
            "6061626364656667686970717273747576777879" +
            "8081828384858687888990919293949596979899";

        internal static int Put(char[] text, int p, long value)
        {
            ulong n = unchecked((ulong)value);
            if (value < 0)
            {
                text[p++] = '-';
                n = unchecked(0UL-n);
            }
            if (n < 10)
            {
                text[p++] = (char)('0'+(int)n);
                return p;
            }
            if (n < 100)
            {
                int i = (int)n*2;
                text[p++] = pairs[i];
                text[p++] = pairs[i+1];
                return p;
            }
            if (n < 10000)
            {
                int upper = (int)n/100;
                int lower = ((int)n-upper*100)*2;
                if (upper >= 10) text[p++] = pairs[upper*2];
                text[p++] = pairs[upper*2+1];
                text[p++] = pairs[lower];
                text[p++] = pairs[lower+1];
                return p;
            }
            int end = p+20, cursor = end;
            while (n >= 100)
            {
                ulong next = n/100;
                int pos = (int)(n-next*100)*2;
                text[--cursor] = pairs[pos+1];
                text[--cursor] = pairs[pos];
                n = next;
            }
            if (n >= 10) text[p++] = pairs[(int)n*2];
            text[p++] = pairs[(int)n*2+1];
            while (cursor < end) text[p++] = text[cursor++];
            return p;
        }
    }
}
