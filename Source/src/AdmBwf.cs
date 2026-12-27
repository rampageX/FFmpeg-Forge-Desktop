using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FFmpegForge
{
    /// 4.1: writes the 7.1.6 Demucs remix as a Dolby Atmos master file: a Broadcast Wave file with ADM metadata
    /// (ITU-R BS.2076 "axml" chunk + "chna" track table) laid out as the Dolby Atmos Master ADM Profile describes,
    /// the interchange format of Atmos production tools: a 7.1.2 bed (L R C LFE Lss Rss Lrs Rrs Lts Rts) and the four
    /// remaining height channels (top front / top rear) as static objects at the positions of those speakers.
    /// The audio is uncompressed PCM, 48 kHz / 24-bit, with a "dbmd" Dolby audio metadata chunk (Atmos segment):
    /// MediaInfo reports "ADM profile: Dolby Atmos Master".
    /// Delivery formats (Dolby Digital Plus JOC, TrueHD) need a Dolby encoder; this is the master they start from.
    public static class AdmBwf
    {
        /// Channel order of the file, as an FFmpeg channel list (FFmpeg keeps the written order).
        public const string Layout = "FL+FR+FC+LFE+SL+SR+BL+BR+TSL+TSR+TFL+TFR+TBL+TBR";
        public const int Channels = 14, Rate = 48000, Bytes = 3;

        struct Bed { public string Name, Label; public int X, Y, Z; public Bed(string n, string l, int x, int y, int z) { Name = n; Label = l; X = x; Y = y; Z = z; } }

        static readonly Bed[] Beds =
        {
            new Bed("RoomCentricLeft", "RC_L", -1, 1, 0), new Bed("RoomCentricRight", "RC_R", 1, 1, 0),
            new Bed("RoomCentricCenter", "RC_C", 0, 1, 0), new Bed("RoomCentricLFE", "RC_LFE", -1, 1, -1),
            new Bed("RoomCentricLeftSideSurround", "RC_Lss", -1, 0, 0), new Bed("RoomCentricRightSideSurround", "RC_Rss", 1, 0, 0),
            new Bed("RoomCentricLeftRearSurround", "RC_Lrs", -1, -1, 0), new Bed("RoomCentricRightRearSurround", "RC_Rrs", 1, -1, 0),
            new Bed("RoomCentricLeftTopSurround", "RC_Lts", -1, 0, 1), new Bed("RoomCentricRightTopSurround", "RC_Rts", 1, 0, 1),
        };
        // static objects: name, X, Y, Z (room-centric, X right, Y front, Z up)
        static readonly string[] ObjNames = { "Top Front Left", "Top Front Right", "Top Rear Left", "Top Rear Right" };
        static readonly double[,] ObjPos = { { -1, 0.5, 1 }, { 1, 0.5, 1 }, { -1, -0.5, 1 }, { 1, -0.5, 1 } };

        static string Tc(long samples)
        {
            long h = samples / (3600L * Rate); samples -= h * 3600L * Rate;
            long m = samples / (60L * Rate); samples -= m * 60L * Rate;
            double s = samples / (double)Rate;
            return h.ToString("00") + ":" + m.ToString("00") + ":" + s.ToString("00.00000", CultureInfo.InvariantCulture);
        }
        static string N(double v) { return v.ToString("0.#####", CultureInfo.InvariantCulture); }
        static string X4(int v) { return v.ToString("X4"); }
        static string X8(int v) { return v.ToString("X8"); }

        static int ChannelId(int track) { return track < 10 ? 0x00011001 + track : 0x00031001 + track - 10; }
        static string PackId(int track) { return track < 10 ? "AP_00011001" : "AP_" + X8(0x00031001 + track - 10); }
        static string ChannelName(int track) { return track < 10 ? Beds[track].Name : ObjNames[track - 10]; }

        public static string Axml(long samples, string title)
        {
            string end = Tc(samples);
            var x = new StringBuilder();
            x.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            x.Append("<ebuCoreMain xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns=\"urn:ebu:metadata-schema:ebuCore_2014\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:schemaLocation=\"urn:ebu:metadata-schema:ebuCore_2014 EBU_CORE_20140201.xsd\" xml:lang=\"en\">\n");
            x.Append("<coreMetadata>\n<format>\n<audioFormatExtended>\n");
            x.Append("<audioProgramme audioProgrammeID=\"APR_1001\" audioProgrammeName=\"Atmos_Master\" start=\"00:00:00.00000\" end=\"" + end + "\">\n");
            for (int i = 0; i < 1 + ObjNames.Length; i++) x.Append("<audioContentIDRef>ACO_" + X4(0x1001 + i) + "</audioContentIDRef>\n");
            x.Append("</audioProgramme>\n");
            x.Append("<audioContent audioContentID=\"ACO_1001\" audioContentName=\"Bed 1\">\n<audioObjectIDRef>AO_1001</audioObjectIDRef>\n<dialogue mixedContentKind=\"0\">2</dialogue>\n</audioContent>\n");
            for (int i = 0; i < ObjNames.Length; i++)
                x.Append("<audioContent audioContentID=\"ACO_" + X4(0x1002 + i) + "\" audioContentName=\"" + ObjNames[i] + "\">\n<audioObjectIDRef>AO_" + X4(0x100B + i) + "</audioObjectIDRef>\n<dialogue mixedContentKind=\"0\">2</dialogue>\n</audioContent>\n");
            x.Append("<audioObject audioObjectID=\"AO_1001\" audioObjectName=\"Bed 1\" start=\"00:00:00.00000\" duration=\"" + end + "\">\n<audioPackFormatIDRef>AP_00011001</audioPackFormatIDRef>\n");
            for (int t = 0; t < 10; t++) x.Append("<audioTrackUIDRef>ATU_" + X8(t + 1) + "</audioTrackUIDRef>\n");
            x.Append("</audioObject>\n");
            for (int i = 0; i < ObjNames.Length; i++)
                x.Append("<audioObject audioObjectID=\"AO_" + X4(0x100B + i) + "\" audioObjectName=\"" + ObjNames[i] + "\" start=\"00:00:00.00000\" duration=\"" + end + "\">\n<audioPackFormatIDRef>" + PackId(10 + i) + "</audioPackFormatIDRef>\n<audioTrackUIDRef>ATU_" + X8(11 + i) + "</audioTrackUIDRef>\n</audioObject>\n");
            x.Append("<audioPackFormat audioPackFormatID=\"AP_00011001\" audioPackFormatName=\"AtmosCustomPackFormat1\" typeLabel=\"0001\" typeDefinition=\"DirectSpeakers\">\n");
            for (int t = 0; t < 10; t++) x.Append("<audioChannelFormatIDRef>AC_" + X8(ChannelId(t)) + "</audioChannelFormatIDRef>\n");
            x.Append("</audioPackFormat>\n");
            for (int i = 0; i < ObjNames.Length; i++)
                x.Append("<audioPackFormat audioPackFormatID=\"" + PackId(10 + i) + "\" audioPackFormatName=\"AtmosCustomPackFormat" + (2 + i) + "\" typeLabel=\"0003\" typeDefinition=\"Objects\">\n<audioChannelFormatIDRef>AC_" + X8(ChannelId(10 + i)) + "</audioChannelFormatIDRef>\n</audioPackFormat>\n");
            for (int t = 0; t < 10; t++)
            {
                string id = X8(ChannelId(t)); var b = Beds[t];
                x.Append("<audioChannelFormat audioChannelFormatID=\"AC_" + id + "\" audioChannelFormatName=\"" + b.Name + "\" typeLabel=\"0001\" typeDefinition=\"DirectSpeakers\">\n");
                x.Append("<audioBlockFormat audioBlockFormatID=\"AB_" + id + "_00000001\">\n<speakerLabel>" + b.Label + "</speakerLabel>\n<cartesian>1</cartesian>\n");
                x.Append("<position coordinate=\"X\">" + b.X + "</position>\n<position coordinate=\"Y\">" + b.Y + "</position>\n<position coordinate=\"Z\">" + b.Z + "</position>\n");
                x.Append("</audioBlockFormat>\n</audioChannelFormat>\n");
            }
            for (int i = 0; i < ObjNames.Length; i++)
            {
                string id = X8(ChannelId(10 + i));
                x.Append("<audioChannelFormat audioChannelFormatID=\"AC_" + id + "\" audioChannelFormatName=\"" + ObjNames[i] + "\" typeLabel=\"0003\" typeDefinition=\"Objects\">\n");
                x.Append("<audioBlockFormat audioBlockFormatID=\"AB_" + id + "_00000001\" rtime=\"00:00:00.00000\" duration=\"" + end + "\">\n<cartesian>1</cartesian>\n");
                x.Append("<position coordinate=\"X\">" + N(ObjPos[i, 0]) + "</position>\n<position coordinate=\"Y\">" + N(ObjPos[i, 1]) + "</position>\n<position coordinate=\"Z\">" + N(ObjPos[i, 2]) + "</position>\n");
                x.Append("<width>0</width>\n<height>0</height>\n<depth>0</depth>\n<gain>1</gain>\n<jumpPosition interpolationLength=\"0\">1</jumpPosition>\n");
                x.Append("</audioBlockFormat>\n</audioChannelFormat>\n");
            }
            for (int t = 0; t < Channels; t++)
            {
                string id = X8(ChannelId(t));
                x.Append("<audioStreamFormat audioStreamFormatID=\"AS_" + id + "\" audioStreamFormatName=\"PCM_" + ChannelName(t) + "\" formatLabel=\"0001\" formatDefinition=\"PCM\">\n");
                x.Append("<audioChannelFormatIDRef>AC_" + id + "</audioChannelFormatIDRef>\n<audioPackFormatIDRef>" + PackId(t) + "</audioPackFormatIDRef>\n<audioTrackFormatIDRef>AT_" + id + "_01</audioTrackFormatIDRef>\n</audioStreamFormat>\n");
            }
            for (int t = 0; t < Channels; t++)
            {
                string id = X8(ChannelId(t));
                x.Append("<audioTrackFormat audioTrackFormatID=\"AT_" + id + "_01\" audioTrackFormatName=\"PCM_" + ChannelName(t) + "\" formatLabel=\"0001\" formatDefinition=\"PCM\">\n<audioStreamFormatIDRef>AS_" + id + "</audioStreamFormatIDRef>\n</audioTrackFormat>\n");
            }
            for (int t = 0; t < Channels; t++)
                x.Append("<audioTrackUID UID=\"ATU_" + X8(t + 1) + "\" sampleRate=\"" + Rate + "\" bitDepth=\"24\">\n<audioTrackFormatIDRef>AT_" + X8(ChannelId(t)) + "_01</audioTrackFormatIDRef>\n<audioPackFormatIDRef>" + PackId(t) + "</audioPackFormatIDRef>\n</audioTrackUID>\n");
            x.Append("</audioFormatExtended>\n</format>\n</coreMetadata>\n</ebuCoreMain>\n");
            return x.ToString();
        }

        static byte[] Chna()
        {
            var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms))
            {
                w.Write((ushort)Channels); w.Write((ushort)Channels);
                for (int t = 0; t < Channels; t++)
                {
                    w.Write((ushort)(t + 1));
                    w.Write(Encoding.ASCII.GetBytes("ATU_" + X8(t + 1)));                 // 12
                    w.Write(Encoding.ASCII.GetBytes("AT_" + X8(ChannelId(t)) + "_01"));  // 14
                    w.Write(Encoding.ASCII.GetBytes(PackId(t)));                        // 11
                    w.Write((byte)0);                                                   // padding
                }
            }
            return ms.ToArray();
        }

        /// Dolby audio metadata chunk ("dbmd") with a Dolby Atmos metadata segment (id 9): the renderer settings an
        /// Atmos master carries next to the ADM. Written with neutral values: writing application FFmpeg Forge,
        /// 5.1-to-2.0 downmix Lo/Ro, no frame rate, first frame of action 00:00:00, 5.1.x downmix not indicated.
        static byte[] Dbmd()
        {
            var p = new byte[168];
            byte[] tool = Encoding.ASCII.GetBytes(AppInfo.Name + " " + AppInfo.Version);
            Array.Copy(tool, 0, p, 32, Math.Min(tool.Length, 63));         // content_creation_tool (64 bytes)
            var v = (AppInfo.Version + ".0.0").Split('.');
            int vi;
            for (int i = 0; i < 3; i++) p[96 + i] = (byte)(int.TryParse(v[i], out vi) ? vi : 0);   // version, big-endian x.y.z
            p[139] = 1 << 4;      // downmix_type_5to2 = Lo/Ro, phase shift off
            p[152] = 4;           // warp_mode (5.1.x downmix) = not indicated
            var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms))
            {
                w.Write((uint)0x01000006);                                     // dbmd version
                w.Write((byte)9); w.Write((ushort)p.Length); w.Write(p);
                int sum = (p.Length & 0xFF) + (p.Length >> 8);
                foreach (var b in p) sum += b;
                w.Write((byte)((-sum) & 0xFF));                                // segment checksum: size + payload + checksum = 0 (mod 256)
                w.Write((byte)0);                                              // end of the segments
            }
            return ms.ToArray();
        }

        static void Chunk(BinaryWriter w, string id, byte[] data)
        {
            w.Write(Encoding.ASCII.GetBytes(id)); w.Write((uint)data.Length); w.Write(data);
            if ((data.Length & 1) != 0) w.Write((byte)0);
        }

        /// raw: interleaved signed 24-bit little-endian PCM, 14 channels in Layout order, 48 kHz. Writes RIFF/WAVE
        /// (BW64 with a ds64 chunk when the file passes 4 GB), the chna table before the audio and the axml after it.
        public static void Write(string raw, string output, string title)
        {
            long dataLen = new FileInfo(raw).Length;
            int frame = Channels * Bytes;
            dataLen -= dataLen % frame;
            long samples = dataLen / frame;
            byte[] axml = Encoding.UTF8.GetBytes(Axml(samples, title));
            byte[] chna = Chna();
            byte[] dbmd = Dbmd();
            var fmt = new MemoryStream();
            using (var f = new BinaryWriter(fmt))
            {
                f.Write((ushort)1); f.Write((ushort)Channels); f.Write((uint)Rate); f.Write((uint)(Rate * frame)); f.Write((ushort)frame); f.Write((ushort)24);
            }
            byte[] fmtB = fmt.ToArray();
            long riffSize = 4 + (8 + 28) + (8 + fmtB.Length) + (8 + chna.Length + (chna.Length & 1)) + (8 + dataLen + (dataLen & 1)) + (8 + axml.Length + (axml.Length & 1)) + (8 + dbmd.Length + (dbmd.Length & 1));
            bool big = riffSize > uint.MaxValue || dataLen > uint.MaxValue;
            using (var fs = new FileStream(output, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(Encoding.ASCII.GetBytes(big ? "BW64" : "RIFF")); w.Write(big ? uint.MaxValue : (uint)riffSize); w.Write(Encoding.ASCII.GetBytes("WAVE"));
                var ds = new byte[28];
                if (big)
                {
                    BitConverter.GetBytes(riffSize).CopyTo(ds, 0); BitConverter.GetBytes(dataLen).CopyTo(ds, 8); BitConverter.GetBytes(samples).CopyTo(ds, 16);
                    Chunk(w, "ds64", ds);
                }
                else Chunk(w, "JUNK", ds);      // room for a ds64 chunk, as BS.2088 recommends
                Chunk(w, "fmt ", fmtB);
                Chunk(w, "chna", chna);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(big ? uint.MaxValue : (uint)dataLen);
                w.Flush();
                using (var rs = new FileStream(raw, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                {
                    var buf = new byte[1 << 20]; long left = dataLen;
                    while (left > 0)
                    {
                        int n = rs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n <= 0) throw new IOException("The audio ended early.");
                        fs.Write(buf, 0, n); left -= n;
                    }
                }
                if ((dataLen & 1) != 0) w.Write((byte)0);
                Chunk(w, "axml", axml);
                Chunk(w, "dbmd", dbmd);
            }
        }
    }
}
