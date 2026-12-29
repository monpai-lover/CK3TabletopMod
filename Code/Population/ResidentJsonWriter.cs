using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;

namespace CK3TabletopMod
{
    // Only used for the raw file path. Finish any buffered scalar or separator
    // before sending a fully encoded run to the same file, in sequence.
    internal sealed class ResidentUtf8Writer : StreamWriter
    {
        internal long Preencoded;
        public ResidentUtf8Writer(Stream stream, bool leaveOpen)
            : base(stream,new UTF8Encoding(false,true),65536,leaveOpen) { }

        internal void WriteBlock(byte[] bytes, int offset, int length)
        {
            Flush();
            BaseStream.Write(bytes,offset,length);
            Preencoded += length;
        }
    }

    // Parallel formatting, synchronous file transaction. A worker sees only
    // plain save records, never a Unity object, a shared serializer or a file.
    // The owner writes the joined blocks in the original list order.
    internal sealed class ResidentJsonWriter : JsonTextWriter
    {
        const int Size = 1024;
        readonly TextWriter output;
        public ResidentJsonWriter(TextWriter output) : base(output) { this.output = output; }

        internal sealed class Buffer : TextWriter
        {
            internal char[] Text = new char[Size * 384];
            internal int Used;
            public override Encoding Encoding { get { return Encoding.Unicode; } }
            public override IFormatProvider FormatProvider { get { return CultureInfo.InvariantCulture; } }

            void Ensure(int extra)
            {
                if (Used + extra > Text.Length)
                    Array.Resize(ref Text,Math.Max(Text.Length*2,Used+extra));
            }

            public override void Write(char value)
            {
                Ensure(1);
                Text[Used++] = value;
            }

            public override void Write(char[] value, int index, int count)
            {
                Ensure(count);
                Array.Copy(value,index,Text,Used,count);
                Used += count;
            }

            public override void Write(string value)
            {
                if (value == null) return;
                Ensure(value.Length);
                value.CopyTo(0,Text,Used,value.Length);
                Used += value.Length;
            }

            // Known property names contain only ASCII letters and underscores.
            // Values, in contrast, can include any Unicode or control character.
            void Key(string name)
            {
                Ensure(name.Length+4);
                int cursor = Used;
                if (Text[cursor-1] != '{') Text[cursor++] = ',';
                Text[cursor++] = '"';
                name.CopyTo(0,Text,cursor,name.Length);
                cursor += name.Length;
                Text[cursor++] = '"';
                Text[cursor++] = ':';
                Used = cursor;
            }

            void Quoted(string value)
            {
                if (value == null) { Write("null"); return; }
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    if (c < 32 || c == '"' || c == '\\' || c == '\u0085' || c == '\u2028' ||
                        c == '\u2029' || char.IsSurrogate(c))
                    {
                        Write(JsonConvert.ToString(value));
                        return;
                    }
                }
                Write('"');
                Write(value);
                Write('"');
            }

            void Number(string name, long value)
            {
                Key(name);
                Digits(value);
            }

            void Digits(long value)
            {
                Ensure(22);
                Used = ResidentDigits.Put(Text,Used,value);
            }

            // Explicitly mirror the supported ActorData contract, preserving
            // property order, 64-bit IDs, empty arrays and the native round-trip
            // double representation. Other schemas use the original serializer.
            static readonly Action<Buffer,int> integer = (b,v) => b.Digits(v);
            static readonly Action<Buffer,long> id = (b,v) => b.Digits(v);
            static readonly Action<Buffer,bool> boolean = (b,v) => b.Write(v ? "true" : "false");
            static readonly Action<Buffer,float> fraction = (b,v) =>
            {
                b.Ensure(ResidentTimes.Space);
                int n=ResidentTimes.Scalar(v,b.Text,b.Used);
                if(n!=0) b.Used+=n;
                else b.Write(JsonConvert.ToString(v));
            };
            static readonly Action<Buffer,string> label = (b,v) => b.Quoted(v);

            // The game's converter writes the dictionary itself. A key
            // from a mod needs the same escape handling as a string value.
            void Table<T>(string name, CustomDataContainer<T> map, Action<Buffer,T> put)
            {
                Key(name);
                Write('{');
                bool comma = false;
                foreach (var pair in map.dict)
                {
                    if (comma) Write(',');
                    Quoted(pair.Key);
                    Write(':');
                    put(this,pair.Value);
                    comma = true;
                }
                Write('}');
            }

            internal void Record(ActorData a) { RecordNamed(a,default(ResidentWorld.NameRange)); }

            internal void RecordNamed(ActorData a,ResidentWorld.NameRange labelText)
            {
                Write('{');
                if (a.saved_items != null)
                {
                    Key("saved_items");
                    Write('[');
                    for (int i = 0; i < a.saved_items.Count; i++)
                    {
                        if (i > 0) Write(',');
                        Digits(a.saved_items[i]);
                    }
                    Write(']');
                }
                if (a.inventory != null)
                {
                    Key("inventory");
                    Write("{\"dict\":{");
                    foreach (var pair in a.inventory.dict)
                    {
                        Quoted(pair.Key);
                        Write(":{\"id\":");
                        Quoted(pair.Value.id);
                        Write(",\"amount\":");
                        Digits(pair.Value.amount);
                        Write('}');
                    }
                    Write("}}");
                }
                if (a.x != 0) Number("x",a.x);
                if (a.y != 0) Number("y",a.y);
                if (a.homeBuildingID != -1) Number("homeBuildingID",a.homeBuildingID);
                Number("profession",(int)a.profession);
                if (a.saved_traits != null)
                {
                    Key("saved_traits");
                    Write('[');
                    for (int i = 0; i < a.saved_traits.Count; i++)
                    {
                        if (i > 0) Write(',');
                        Quoted(a.saved_traits[i]);
                    }
                    Write(']');
                }
                if (a.custom_data_int != null) Table("custom_data_int",a.custom_data_int,integer);
                if (a.custom_data_long != null) Table("custom_data_long",a.custom_data_long,id);
                if (a.custom_data_float != null) Table("custom_data_float",a.custom_data_float,fraction);
                if (a.custom_data_bool != null) Table("custom_data_bool",a.custom_data_bool,boolean);
                if (a.custom_data_string != null) Table("custom_data_string",a.custom_data_string,label);
                if (a.cityID != -1) Number("cityID",a.cityID);
                if (a.civ_kingdom_id != -1) Number("civ_kingdom_id",a.civ_kingdom_id);
                if (a.favorite_food != "") { Key("favorite_food"); Quoted(a.favorite_food); }
                if (a.sex != ActorSex.Male) Number("sex",(int)a.sex);
                if (a.head != -1) Number("head",a.head);
                if (a.culture != -1) Number("culture",a.culture);
                if (a.subspecies != -1) Number("subspecies",a.subspecies);
                if (a.language != -1) Number("language",a.language);
                if (a.religion != -1) Number("religion",a.religion);
                if (a.family != -1) Number("family",a.family);
                if (a.lover != -1) Number("lover",a.lover);
                if (a.best_friend_id != -1) Number("best_friend_id",a.best_friend_id);
                if (a.asset_id != null) { Key("asset_id"); Quoted(a.asset_id); }
                if (a.food_consumed != 0) Number("food_consumed",a.food_consumed);
                if (a.age_overgrowth != 1) Number("age_overgrowth",a.age_overgrowth);
                if (a.births != 0) Number("births",a.births);
                if (a.parent_id_1 != -1) Number("parent_id_1",a.parent_id_1);
                if (a.parent_id_2 != -1) Number("parent_id_2",a.parent_id_2);
                if (a.ancestor_family != -1) Number("ancestor_family",a.ancestor_family);
                if (a.generation != 1) Number("generation",a.generation);
                if (a.loot != 0) Number("loot",a.loot);
                if (a.money != 0) Number("money",a.money);
                if (a.nutrition != 0) Number("nutrition",a.nutrition);
                if (a.happiness != 0) Number("happiness",a.happiness);
                if (a.stamina != 0) Number("stamina",a.stamina);
                if (a.mana != 0) Number("mana",a.mana);
                if (a.experience != 0) Number("experience",a.experience);
                if (a.phenotype_shade != 0) Number("phenotype_shade",a.phenotype_shade);
                if (a.phenotype_index != 0) Number("phenotype_index",a.phenotype_index);
                if (a.health != 100) Number("health",a.health);
                if (a.id != -1) Number("id",a.id);
                if (labelText.Chars!=null)
                {
                    Key("name");
                    Write('"');
                    Write(labelText.Chars,labelText.Offset,labelText.Length);
                    Write('"');
                }
                else if (a.name != null) { Key("name"); Quoted(a.name); }
                if (a.created_time != 0)
                {
                    Key("created_time");
                    Ensure(ResidentTimes.Space);
                    int n=ResidentTimes.Timestamp(a.created_time,Text,Used);
                    if(n!=0) Used+=n;
                    else Write(JsonConvert.ToString(a.created_time));
                }
                Write('}');
            }
        }

        struct Piece
        {
            // Length zero denotes an unmodified native entry, at index Offset.
            internal int Offset, Length, EncodedOffset, EncodedCount;
        }

        sealed class Block
        {
            readonly Buffer text = new Buffer();
            readonly Piece[] pieces = new Piece[Size];
            int count, direct;
            readonly ActorData scratch = new ActorData();
            ActorBag scratchBag;
            readonly ResidentWorld.Notes.Scratch notes;
            readonly Encoding utf8;
            byte[] bytes;
            internal Block(bool withNotes, bool preencode)
            {
                if (preencode) utf8 = new UTF8Encoding(false,true);
                if (withNotes) notes = new ResidentWorld.Notes.Scratch();
            }
            readonly List<long> gear = new List<long>(16);
            readonly List<string> traits = new List<string>(16);

            internal void Format(List<ActorData> actors, int start)
            {
                var stream = actors as ResidentWorld.AutoList;
                if (stream != null && scratchBag == null) scratchBag = ResidentWorld.Compact.NewBag();
                int end = Math.Min(stream?.Total ?? actors.Count,start+Size);
                text.Used = count = direct = 0;
                bool extend = false;
                for (int j = start; j < end; j++)
                {
                    var labelText=default(ResidentWorld.NameRange);
                    var a = stream == null ? actors[j] :
                        stream.ReadForBuffer(j,scratch,traits,scratchBag,gear,notes,true,out labelText);
                    // Only Compact.Fill can return this private scratch object.
                    // Its immutable fields passed Simple at capture. Ordinary
                    // actor data is mutable and must be checked on every save.
                    if ((!ReferenceEquals(a,scratch) && !ResidentWorld.Resident.Simple(a)) ||
                        a.name?.Length > 512 || a.asset_id?.Length > 256 ||
                        double.IsNaN(a.created_time) || double.IsInfinity(a.created_time))
                    {
                        pieces[count++] = new Piece { Offset = j };
                        extend = false;
                        continue;
                    }
                    // Newtonsoft inserts commas between pieces, the local
                    // buffer only separates consecutive simple records.
                    if (extend) text.Write(',');
                    else pieces[count++] = new Piece { Offset = text.Used };
                    text.RecordNamed(a,labelText);
                    pieces[count-1].Length = text.Used - pieces[count-1].Offset;
                    direct++;
                    extend = true;
                }
                if (utf8 != null) Preencode();
            }

            // Each run starts with '{' and ends with '}', so it cannot split
            // a surrogate pair. Keep small or unusually large runs on the
            // standard path and bound the extra capacity of each worker.
            void Preencode()
            {
                int position = 0;
                for (int i = 0; i < count; i++)
                {
                    int length = pieces[i].Length;
                    if (length < 16384 || length > 1024*1024) continue;
                    int start = pieces[i].Offset;
                    int size = utf8.GetByteCount(text.Text,start,length);
                    int need = position+size;
                    if (need > 2*1024*1024) continue;
                    if (bytes == null || bytes.Length < need)
                        Array.Resize(ref bytes,Math.Min(2*1024*1024,need+65536));
                    pieces[i].EncodedOffset = position;
                    pieces[i].EncodedCount = utf8.GetBytes(text.Text,start,length,bytes,position);
                    position += pieces[i].EncodedCount;
                }
            }

            internal int Emit(ResidentJsonWriter writer, List<ActorData> actors)
            {
                for (int i = 0; i < count; i++)
                {
                    var piece = pieces[i];
                    if (piece.Length == 0)
                        JsonHelper.writer.Serialize(writer,actors is ResidentWorld.AutoList stream ?
                            stream.Read(piece.Offset,null,null) : actors[piece.Offset]);
                    else
                    {
                        // Let Newtonsoft own the comma and state transition.
                        // Send the payload without a save-sized temporary string.
                        writer.WriteRawValue(string.Empty);
                        if (piece.EncodedCount != 0)
                            ((ResidentUtf8Writer)writer.output).WriteBlock(bytes,piece.EncodedOffset,piece.EncodedCount);
                        else writer.output.Write(text.Text,piece.Offset,piece.Length);
                    }
                }
                return direct;
            }
        }

        internal static int Encode(ResidentJsonWriter writer, List<ActorData> actors)
        {
            var stream = actors as ResidentWorld.AutoList;
            bool withNotes = stream != null && stream.WithNotes;
            bool preencode = writer.output is ResidentUtf8Writer;
            int count = stream?.Total ?? actors.Count;
            int width = Math.Max(1, Math.Min(8,Environment.ProcessorCount/2));
            if (width == 1)
            {
                var serial = new Block(withNotes,preencode);
                int total = 0;
                for (int i = 0; i < count; i += Size)
                {
                    serial.Format(actors,i);
                    total += serial.Emit(writer,actors);
                }
                return total;
            }
            // Keep exactly one completed batch ahead of the file. Compressing
            // a previous batch can overlap formatting the next one. Neither
            // the native serializer nor a file handle leaves the calling thread.
            var ready = new Block[width];
            var filling = new Block[width];
            for (int i = 0; i < width; i++)
            {
                ready[i] = new Block(withNotes,preencode);
                filling[i] = new Block(withNotes,preencode);
            }
            int offset = 0, direct = 0, pending = 0;
            Action<int> format = i => filling[i].Format(actors,offset+i*Size);
            Action emit = () => {
                for (int i = 0; i < pending; i++) direct += ready[i].Emit(writer,actors);
            };
            using (var workers = new ResidentWorkers(width-1))
            {
                while (offset < count)
                {
                    int n = Math.Min(width,(count-offset+Size-1)/Size);
                    workers.Run(n,format,CancellationToken.None,pending == 0 ? null : emit);
                    var old = ready;
                    ready = filling;
                    filling = old;
                    pending = n;
                    offset += n*Size;
                }
                emit();
            }
            return direct;
        }
    }
}
