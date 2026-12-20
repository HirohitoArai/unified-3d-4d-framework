// Negative (and boundary-positive) validation tests for PlexV2.cs.
//
// Run from the plex-v2 directory:
//   python3 run_validation_tests.py
// or directly:
//   dotnet run --project validation-tests
//
// Reader cases are raw byte constructions (chunk CRCs recomputed unless
// the case is CRC corruption itself), so each rejection is attributable
// to the one defect named. Writer cases mutate a valid PlexData and
// also assert the pre-existing output file is left untouched.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PlexV2;

namespace ValidationTests
{
    static class Program
    {
        static int passed, failed;
        static string dir;

        static void Check(string name, bool condition, string detail = "")
        {
            if (condition) passed++; else failed++;
            Console.WriteLine((condition ? "PASS " : "FAIL ") + name +
                              (detail.Length > 0 ? "  " + detail : ""));
        }

        static string PathFor(string name)
        {
            var safe = new StringBuilder();
            foreach (char c in name)
                safe.Append(char.IsLetterOrDigit(c) ? c : '_');
            return Path.Combine(dir, safe + ".plex");
        }

        // Reader must reject these bytes with a message containing needle.
        static void Reject(string name, byte[] bytes, string needle)
        {
            string path = PathFor(name);
            File.WriteAllBytes(path, bytes);
            try
            {
                PlexFile.Read(path);
                Check(name, false, "read succeeded, expected rejection");
            }
            catch (PlexException e)
            {
                Check(name, e.Message.Contains(needle),
                      "message: " + e.Message);
            }
            catch (Exception e)
            {
                Check(name, false, "wrong exception " +
                      e.GetType().Name + ": " + e.Message);
            }
        }

        static PlexData Accept(string name, byte[] bytes)
        {
            string path = PathFor(name);
            File.WriteAllBytes(path, bytes);
            try
            {
                var data = PlexFile.Read(path);
                Check(name, true);
                return data;
            }
            catch (Exception e)
            {
                Check(name, false, "unexpected " + e.GetType().Name +
                      ": " + e.Message);
                return null;
            }
        }

        // Writer must reject this data and leave the output file intact.
        static void RejectWrite(string name, PlexData data, string needle,
                                bool includeCenters = true,
                                List<string> chunkOrder = null,
                                List<(string, byte[])> extraUnknown = null)
        {
            string path = PathFor("write " + name);
            byte[] sentinel = Encoding.ASCII.GetBytes("do not truncate");
            File.WriteAllBytes(path, sentinel);
            try
            {
                PlexFile.Write(path, data, includeCenters, chunkOrder,
                               extraUnknown);
                Check("writer rejects " + name, false,
                      "write succeeded, expected rejection");
            }
            catch (PlexException e)
            {
                bool intact = File.ReadAllBytes(path).SequenceEqual(sentinel);
                Check("writer rejects " + name,
                      e.Message.Contains(needle) && intact,
                      "message: " + e.Message +
                      (intact ? "" : " (output file was modified!)"));
            }
            catch (Exception e)
            {
                Check("writer rejects " + name, false, "wrong exception " +
                      e.GetType().Name + ": " + e.Message);
            }
        }

        // ---- raw construction helpers ----
        static byte[] Chunk(string type, byte[] payload,
                            bool corruptCrc = false,
                            ulong? lengthOverride = null)
        {
            var bytes = new List<byte>();
            bytes.AddRange(Encoding.ASCII.GetBytes(type));
            bytes.AddRange(BitConverter.GetBytes(
                lengthOverride ?? (ulong)payload.Length));
            bytes.AddRange(payload);
            uint crc = Crc32.Compute(bytes.ToArray(), 0, bytes.Count);
            if (corruptCrc) crc ^= 0xFF;
            bytes.AddRange(BitConverter.GetBytes(crc));
            return bytes.ToArray();
        }

        static byte[] ChunkRawType(byte[] type, byte[] payload)
        {
            var bytes = new List<byte>();
            bytes.AddRange(type);
            bytes.AddRange(BitConverter.GetBytes((ulong)payload.Length));
            bytes.AddRange(payload);
            uint crc = Crc32.Compute(bytes.ToArray(), 0, bytes.Count);
            bytes.AddRange(BitConverter.GetBytes(crc));
            return bytes.ToArray();
        }

        static byte[] FileBytes(ushort major, ushort minor,
                                params byte[][] chunks)
        {
            var bytes = new List<byte>();
            bytes.AddRange(Encoding.ASCII.GetBytes("PLEX"));
            bytes.AddRange(BitConverter.GetBytes(major));
            bytes.AddRange(BitConverter.GetBytes(minor));
            foreach (var chunk in chunks) bytes.AddRange(chunk);
            return bytes.ToArray();
        }

        static byte[] Meta(int dimension = 2, uint reserved = 0,
                           ulong vertexCount = 3,
                           ulong creation = 1700000000,
                           ulong modified = 1700003600,
                           byte[] software = null,
                           uint? softwareLength = null,
                           byte[] trailing = null)
        {
            software = software ?? Encoding.UTF8.GetBytes("validation");
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(dimension);
                w.Write(reserved);
                w.Write(vertexCount);
                w.Write(creation);
                w.Write(modified);
                w.Write(softwareLength ?? (uint)software.Length);
                w.Write(software);
                if (trailing != null) w.Write(trailing);
                w.Flush();
                return ms.ToArray();
            }
        }

        static byte[] Floats(params float[] values)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                foreach (float x in values) w.Write(x);
                w.Flush();
                return ms.ToArray();
            }
        }

        static byte[] Doubles(params double[] values)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                foreach (double x in values) w.Write(x);
                w.Flush();
                return ms.ToArray();
            }
        }

        static byte[] Face(ulong facetCount, params uint[] indices)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(facetCount);
                foreach (uint i in indices) w.Write(i);
                w.Flush();
                return ms.ToArray();
            }
        }

        // Baseline valid mesh: N=2, V=3, F=1, non-unit normal (0,2).
        static byte[] MetaChunk() => Chunk("META", Meta());
        static byte[] VertChunk() =>
            Chunk("VERT", Floats(0, 0, 1, 0, 0, 1));
        static byte[] VerdChunk() =>
            Chunk("VERD", Doubles(0, 0, 1, 0, 0, 1));
        static byte[] FaceChunk() => Chunk("FACE", Face(1, 0, 1));
        static byte[] NormChunk() => Chunk("NORM", Floats(0, 2));
        static byte[] NrmdChunk() => Chunk("NRMD", Doubles(0, 2));
        static byte[] CentChunk() => Chunk("CENT", Floats(0.5f, 0));
        static byte[] CntdChunk() => Chunk("CNTD", Doubles(0.5, 0));

        static byte[] Valid(params byte[][] extra)
        {
            var chunks = new List<byte[]>
            {
                MetaChunk(), VertChunk(), FaceChunk(), NormChunk(),
                CentChunk(),
            };
            chunks.AddRange(extra);
            return FileBytes(2, 0, chunks.ToArray());
        }

        static PlexData ValidData()
        {
            return new PlexData
            {
                Dimension = 2,
                Vertices = new List<double[]>
                {
                    new[] { 0.0, 0.0 }, new[] { 1.0, 0.0 },
                    new[] { 0.0, 1.0 },
                },
                Facets = new List<uint[]> { new uint[] { 0, 1 } },
                Normals = new List<double[]> { new[] { 0.0, 2.0 } },
                Centers = new List<double[]> { new[] { 0.5, 0.0 } },
                CreationTime = 1700000000,
                ModifiedTime = 1700003600,
                SoftwareName = "validation",
            };
        }

        static List<string> ChunkTypesInFile(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            var types = new List<string>();
            int pos = 8;
            while (pos < raw.Length)
            {
                types.Add(Encoding.ASCII.GetString(raw, pos, 4));
                ulong length = BitConverter.ToUInt64(raw, pos + 4);
                pos += 12 + (int)length + 4;
            }
            return types;
        }

        static int Main()
        {
            dir = Path.Combine(AppContext.BaseDirectory, "test-output");
            Directory.CreateDirectory(dir);
            byte[] valid = Valid();

            // ---------- positive controls ----------
            var data = Accept("valid file (non-unit normal)", valid);
            Check("valid file fields",
                  data != null && data.Dimension == 2 &&
                  data.Vertices.Count == 3 && data.Facets.Count == 1 &&
                  data.Normals[0][1] == 2.0 &&
                  data.CreationTime == 1700000000 &&
                  data.ModifiedTime == 1700003600 &&
                  data.SoftwareName == "validation" &&
                  data.MinorVersion == 0);
            Accept("valid double precision",
                   FileBytes(2, 0, MetaChunk(), VerdChunk(), FaceChunk(),
                             NrmdChunk(), CntdChunk()));
            Accept("valid mixed precision",
                   FileBytes(2, 0, MetaChunk(), VerdChunk(), FaceChunk(),
                             NormChunk(), CntdChunk()));
            var noCenter = Accept("valid without center chunk",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             NormChunk()));
            Check("center computed as vertex mean",
                  noCenter != null && noCenter.CentersComputed &&
                  noCenter.Centers[0][0] == 0.5 &&
                  noCenter.Centers[0][1] == 0.0);
            Accept("valid dimension 1",
                   FileBytes(2, 0,
                       Chunk("META", Meta(dimension: 1, vertexCount: 2)),
                       Chunk("VERT", Floats(0, 1)),
                       Chunk("FACE", Face(1, 0)),
                       Chunk("NORM", Floats(-3))));
            Accept("valid empty mesh (V=0 F=0)",
                   FileBytes(2, 0,
                       Chunk("META", Meta(vertexCount: 0)),
                       Chunk("VERT", new byte[0]),
                       Chunk("FACE", Face(0)),
                       Chunk("NORM", new byte[0])));
            var minor = Accept("minor version 7 with unknown chunk",
                   FileBytes(2, 7, MetaChunk(),
                             Chunk("xtra", new byte[] { 1, 2, 3 }),
                             VertChunk(), FaceChunk(), NormChunk()));
            Check("minor version preserved in data",
                  minor != null && minor.MinorVersion == 7);
            Accept("minor version 65535, no unknown chunk",
                   FileBytes(2, 65535, MetaChunk(), VertChunk(),
                             FaceChunk(), NormChunk()));
            var defaults = Accept("zero times and empty software name",
                   FileBytes(2, 0,
                       Chunk("META", Meta(creation: 0, modified: 0,
                                          software: new byte[0])),
                       VertChunk(), FaceChunk(), NormChunk()));
            Check("defaults are 0 / empty (unknown)",
                  defaults != null && defaults.CreationTime == 0 &&
                  defaults.ModifiedTime == 0 &&
                  defaults.SoftwareName == "");
            var extreme = Accept("max times and non-ASCII software name",
                   FileBytes(2, 0,
                       Chunk("META", Meta(creation: ulong.MaxValue,
                                          modified: ulong.MaxValue,
                                          software: Encoding.UTF8
                                              .GetBytes("検証 \"x\" \\"))),
                       VertChunk(), FaceChunk(), NormChunk()));
            Check("times and software name carried through unchanged",
                  extreme != null &&
                  extreme.CreationTime == ulong.MaxValue &&
                  extreme.SoftwareName == "検証 \"x\" \\");
            Accept("printable chunk type with space and punctuation",
                   Valid(Chunk("A B!", new byte[] { 9 })));
            Accept("duplicate unknown chunk type",
                   Valid(Chunk("xtra", new byte[] { 1 }),
                         Chunk("xtra", new byte[] { 2 })));
            Accept("empty unknown payload",
                   Valid(Chunk("xtra", new byte[0])));

            // Unknown chunks: raw payload + relative order through a
            // read -> write -> read cycle, interleaved with standards.
            byte[] interleaved = FileBytes(2, 3,
                Chunk("aa01", new byte[] { 1 }),
                MetaChunk(),
                Chunk("bb02", new byte[] { 2, 2 }),
                VertChunk(), FaceChunk(),
                Chunk("aa01", new byte[] { 3, 3, 3 }),
                NormChunk(), CentChunk());
            var withUnknown = Accept("interleaved unknown chunks",
                                     interleaved);
            string rewritten = PathFor("unknown rewritten");
            PlexFile.Write(rewritten, withUnknown);
            var reread = PlexFile.Read(rewritten);
            Check("rewrite reproduces the file byte for byte",
                  File.ReadAllBytes(rewritten).SequenceEqual(interleaved));
            Check("unknown payloads and relative order preserved",
                  reread.UnknownChunks.Count == 3 &&
                  reread.UnknownChunks[0].Type == "aa01" &&
                  reread.UnknownChunks[0].Payload.SequenceEqual(
                      new byte[] { 1 }) &&
                  reread.UnknownChunks[1].Type == "bb02" &&
                  reread.UnknownChunks[1].Payload.SequenceEqual(
                      new byte[] { 2, 2 }) &&
                  reread.UnknownChunks[2].Type == "aa01" &&
                  reread.UnknownChunks[2].Payload.SequenceEqual(
                      new byte[] { 3, 3, 3 }) &&
                  ChunkTypesInFile(rewritten)
                      .Where(t => t == "aa01" || t == "bb02")
                      .SequenceEqual(new[] { "aa01", "bb02", "aa01" }) &&
                  reread.MinorVersion == 3);

            // Precision change on rewrite keeps the chunk position.
            var reprecisioned = PlexFile.Read(PathFor(
                "interleaved unknown chunks"));
            reprecisioned.VertexDouble = true;
            string reprecisionedPath = PathFor("reprecisioned");
            PlexFile.Write(reprecisionedPath, reprecisioned);
            Check("precision change keeps chunk position",
                  ChunkTypesInFile(reprecisionedPath).SequenceEqual(
                      new[]
                      {
                          "aa01", "META", "bb02", "VERD", "FACE",
                          "aa01", "NORM", "CENT",
                      }));

            // ---------- truncation / framing ----------
            Reject("empty file", new byte[0], "shorter than the 8-byte");
            Reject("truncated header", valid.Take(7).ToArray(),
                   "shorter than the 8-byte");
            byte[] badMagic = (byte[])valid.Clone();
            badMagic[0] = (byte)'Q';
            Reject("bad magic", badMagic, "bad magic");
            Reject("header only, no chunks", FileBytes(2, 0),
                   "missing required chunk META");
            Reject("truncated chunk header",
                   valid.Concat(new byte[] { 1, 2, 3 }).ToArray(),
                   "truncated chunk header");
            Reject("trailing garbage byte",
                   valid.Concat(new byte[] { 0 }).ToArray(),
                   "truncated chunk header");
            Reject("truncated payload",
                   valid.Take(valid.Length - 10).ToArray(), "truncated");
            Reject("truncated CRC",
                   valid.Take(valid.Length - 2).ToArray(), "truncated");
            Reject("chunk length one past end of file",
                   Valid(Chunk("xtra", new byte[] { 1, 2 },
                               lengthOverride: 3)),
                   "does not fit");
            Reject("chunk length ulong max (overflow)",
                   FileBytes(2, 0,
                       Chunk("META", Meta(),
                             lengthOverride: ulong.MaxValue)),
                   "does not fit");

            // ---------- version / chunk type ----------
            Reject("major version 1",
                   FileBytes(1, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             NormChunk()),
                   "unsupported major version 1");
            Reject("major version 3",
                   FileBytes(3, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             NormChunk()),
                   "unsupported major version 3");
            Reject("major version 0",
                   FileBytes(0, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             NormChunk()),
                   "unsupported major version 0");
            foreach (byte bad in new byte[] { 0x00, 0x09, 0x1F, 0x7F, 0x80 })
            {
                Reject("non-printable chunk type byte 0x" +
                       bad.ToString("x2"),
                       Valid(ChunkRawType(
                           new[] { (byte)'x', bad, (byte)'r', (byte)'a' },
                           new byte[] { 1 })),
                       "printable ASCII");
            }

            // ---------- CRC ----------
            byte[] crcMeta = (byte[])valid.Clone();
            crcMeta[8 + 12 + 8] ^= 0xFF;   // META payload byte, CRC stale
            Reject("CRC mismatch in META", crcMeta, "CRC mismatch");
            Reject("CRC mismatch in unknown chunk",
                   Valid(Chunk("xtra", new byte[] { 1, 2, 3 },
                               corruptCrc: true)),
                   "CRC mismatch in chunk xtra");
            Reject("CRC mismatch in FACE",
                   FileBytes(2, 0, MetaChunk(), VertChunk(),
                             Chunk("FACE", Face(1, 0, 1),
                                   corruptCrc: true),
                             NormChunk()),
                   "CRC mismatch in chunk FACE");

            // ---------- missing / duplicate / coexistence ----------
            Reject("missing META",
                   FileBytes(2, 0, VertChunk(), FaceChunk(), NormChunk()),
                   "missing required chunk META");
            Reject("missing FACE",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), NormChunk()),
                   "missing required chunk FACE");
            Reject("missing VERT/VERD",
                   FileBytes(2, 0, MetaChunk(), FaceChunk(), NormChunk()),
                   "missing required chunk VERT/VERD");
            Reject("missing NORM/NRMD",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk()),
                   "missing required chunk NORM/NRMD");
            Reject("duplicate META", Valid(MetaChunk()),
                   "duplicate standard chunk META");
            Reject("duplicate FACE", Valid(FaceChunk()),
                   "duplicate standard chunk FACE");
            Reject("duplicate VERT", Valid(VertChunk()),
                   "duplicate standard chunk VERT");
            Reject("duplicate NORM", Valid(NormChunk()),
                   "duplicate standard chunk NORM");
            Reject("duplicate CENT", Valid(CentChunk()),
                   "duplicate standard chunk CENT");
            Reject("VERT and VERD coexist", Valid(VerdChunk()),
                   "both VERT and VERD");
            Reject("NORM and NRMD coexist", Valid(NrmdChunk()),
                   "both NORM and NRMD");
            Reject("CENT and CNTD coexist", Valid(CntdChunk()),
                   "both CENT and CNTD");

            // ---------- META fields ----------
            Reject("dimension 0",
                   FileBytes(2, 0, Chunk("META", Meta(dimension: 0)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "dimension must be >= 1");
            Reject("dimension -1",
                   FileBytes(2, 0, Chunk("META", Meta(dimension: -1)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "dimension must be >= 1");
            Reject("dimension int min",
                   FileBytes(2, 0,
                             Chunk("META", Meta(dimension: int.MinValue)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "dimension must be >= 1");
            Reject("reserved field non-zero",
                   FileBytes(2, 0, Chunk("META", Meta(reserved: 1)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "reserved field must be 0");
            Reject("META payload too short",
                   FileBytes(2, 0,
                             Chunk("META", Meta().Take(35).ToArray()),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "shorter than the 36-byte");
            Reject("META trailing extra byte",
                   FileBytes(2, 0,
                             Chunk("META", Meta(trailing: new byte[] { 0 })),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "expected exactly");
            Reject("software length larger than payload",
                   FileBytes(2, 0,
                             Chunk("META", Meta(softwareLength: 100)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "expected exactly");
            Reject("software length smaller than payload",
                   FileBytes(2, 0,
                             Chunk("META", Meta(softwareLength: 2)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "expected exactly");
            Reject("software length uint max (overflow)",
                   FileBytes(2, 0,
                             Chunk("META",
                                   Meta(softwareLength: uint.MaxValue)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "expected exactly");
            Reject("software name invalid UTF-8",
                   FileBytes(2, 0,
                             Chunk("META",
                                   Meta(software: new byte[] { 0xFF, 0xFE })),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "not valid UTF-8");
            Reject("vertex count 2^32 + 1",
                   FileBytes(2, 0,
                             Chunk("META",
                                   Meta(vertexCount: (1UL << 32) + 1)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "exceeds the maximum");
            Reject("vertex count ulong max",
                   FileBytes(2, 0,
                             Chunk("META", Meta(vertexCount: ulong.MaxValue)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "exceeds the maximum");
            // 2^32 itself is within the cap; it then fails on the exact
            // payload length, proving the cap is inclusive.
            Reject("vertex count exactly 2^32, payload too small",
                   FileBytes(2, 0,
                             Chunk("META", Meta(vertexCount: 1UL << 32)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "VERT payload is");

            // ---------- exact payload lengths / count mismatch ----------
            Reject("VERT payload 4 bytes short",
                   FileBytes(2, 0, MetaChunk(),
                             Chunk("VERT", Floats(0, 0, 1, 0, 0)),
                             FaceChunk(), NormChunk()),
                   "expected exactly");
            Reject("VERT payload 4 bytes long",
                   FileBytes(2, 0, MetaChunk(),
                             Chunk("VERT", Floats(0, 0, 1, 0, 0, 1, 9)),
                             FaceChunk(), NormChunk()),
                   "expected exactly");
            Reject("META vertex count larger than VERT data",
                   FileBytes(2, 0, Chunk("META", Meta(vertexCount: 4)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "expected exactly");
            Reject("VERD payload sized as single precision",
                   FileBytes(2, 0, MetaChunk(),
                             Chunk("VERD", Floats(0, 0, 1, 0, 0, 1)),
                             FaceChunk(), NormChunk()),
                   "expected exactly");
            Reject("FACE payload too short for facet count",
                   FileBytes(2, 0, MetaChunk(), VertChunk(),
                             Chunk("FACE", new byte[] { 1, 0, 0 }),
                             NormChunk()),
                   "shorter than the 8-byte facet count");
            Reject("FACE indices short of facet count",
                   FileBytes(2, 0, MetaChunk(), VertChunk(),
                             Chunk("FACE", Face(2, 0, 1)),
                             NormChunk()),
                   "FACE payload is");
            Reject("FACE trailing extra index",
                   FileBytes(2, 0, MetaChunk(), VertChunk(),
                             Chunk("FACE", Face(1, 0, 1, 2)),
                             NormChunk()),
                   "FACE payload is");
            Reject("facet count huge (length overflow)",
                   FileBytes(2, 0, MetaChunk(), VertChunk(),
                             Chunk("FACE", Face(ulong.MaxValue / 2, 0, 1)),
                             NormChunk()),
                   "FACE payload is");
            Reject("dimension huge (length overflow)",
                   FileBytes(2, 0,
                             Chunk("META",
                                   Meta(dimension: int.MaxValue,
                                        vertexCount: 2)),
                             VertChunk(), FaceChunk(), NormChunk()),
                   "expected exactly");
            Reject("NORM rows fewer than facet count",
                   FileBytes(2, 0, MetaChunk(), VertChunk(),
                             Chunk("FACE", Face(2, 0, 1, 1, 2)),
                             NormChunk()),
                   "NORM payload is");
            Reject("NORM rows more than facet count",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             Chunk("NORM", Floats(0, 2, 0, 2))),
                   "NORM payload is");
            Reject("CENT rows mismatch facet count",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             NormChunk(),
                             Chunk("CENT", Floats(0.5f, 0, 0, 0))),
                   "CENT payload is");
            Reject("CNTD payload sized as single precision",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             NormChunk(),
                             Chunk("CNTD", Floats(0.5f, 0))),
                   "expected exactly");

            // ---------- index range ----------
            Reject("index equal to vertex count",
                   FileBytes(2, 0, MetaChunk(), VertChunk(),
                             Chunk("FACE", Face(1, 0, 3)), NormChunk()),
                   "out of range [0, 3)");
            Reject("index uint max",
                   FileBytes(2, 0, MetaChunk(), VertChunk(),
                             Chunk("FACE", Face(1, 0, uint.MaxValue)),
                             NormChunk()),
                   "out of range [0, 3)");
            Reject("index into empty vertex set",
                   FileBytes(2, 0, Chunk("META", Meta(vertexCount: 0)),
                             Chunk("VERT", new byte[0]),
                             Chunk("FACE", Face(1, 0, 0)), NormChunk()),
                   "out of range [0, 0)");

            // ---------- finite / zero normal ----------
            Reject("vertex NaN (single)",
                   FileBytes(2, 0, MetaChunk(),
                             Chunk("VERT",
                                   Floats(0, 0, float.NaN, 0, 0, 1)),
                             FaceChunk(), NormChunk()),
                   "vertex row 1 component 0 is not finite");
            Reject("vertex +Infinity (double)",
                   FileBytes(2, 0, MetaChunk(),
                             Chunk("VERD",
                                   Doubles(0, 0, double.PositiveInfinity,
                                           0, 0, 1)),
                             FaceChunk(), NormChunk()),
                   "is not finite");
            Reject("vertex -Infinity (single)",
                   FileBytes(2, 0, MetaChunk(),
                             Chunk("VERT",
                                   Floats(0, float.NegativeInfinity,
                                          1, 0, 0, 1)),
                             FaceChunk(), NormChunk()),
                   "is not finite");
            Reject("normal NaN",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             Chunk("NORM", Floats(float.NaN, 0))),
                   "normal row 0 component 0 is not finite");
            Reject("normal Infinity (double)",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             Chunk("NRMD",
                                   Doubles(0, double.PositiveInfinity))),
                   "is not finite");
            Reject("center NaN",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             NormChunk(),
                             Chunk("CENT", Floats(float.NaN, 0))),
                   "center row 0 component 0 is not finite");
            Reject("center -Infinity (double)",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             NormChunk(),
                             Chunk("CNTD",
                                   Doubles(double.NegativeInfinity, 0))),
                   "is not finite");
            Reject("zero normal (single)",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             Chunk("NORM", Floats(0, -0f))),
                   "zero vector");
            Reject("zero normal (double)",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             Chunk("NRMD", Doubles(-0.0, 0.0))),
                   "zero vector");
            Accept("tiny but non-zero normal",
                   FileBytes(2, 0, MetaChunk(), VertChunk(), FaceChunk(),
                             Chunk("NORM", Floats(1e-40f, 0))));

            // ---------- writer-side ----------
            var w = ValidData(); w.Dimension = 0;
            RejectWrite("dimension 0", w, "dimension must be >= 1");
            w = ValidData(); w.Dimension = -2;
            RejectWrite("dimension -2", w, "dimension must be >= 1");
            w = ValidData(); w.Vertices = null;
            RejectWrite("null vertices", w, "must not be null");
            w = ValidData(); w.Vertices[1] = new[] { 1.0 };
            RejectWrite("vertex row wrong length", w,
                        "vertex row 1 must have 2 components");
            w = ValidData(); w.Vertices[0] = null;
            RejectWrite("null vertex row", w, "vertex row 0");
            w = ValidData(); w.Facets[0] = new uint[] { 0, 1, 2 };
            RejectWrite("facet row wrong length", w,
                        "facet 0 must have 2 indices");
            w = ValidData(); w.Facets[0] = new uint[] { 0, 3 };
            RejectWrite("index equal to vertex count", w, "out of range");
            w = ValidData(); w.Normals.Add(new[] { 1.0, 0.0 });
            RejectWrite("normal count mismatch", w,
                        "normal count 2 does not match facet count 1");
            w = ValidData(); w.Centers = new List<double[]>();
            RejectWrite("center count mismatch", w,
                        "center count 0 does not match facet count 1");
            w = ValidData(); w.Vertices[0][0] = double.NaN;
            RejectWrite("vertex NaN", w, "not finite");
            w = ValidData(); w.Normals[0][1] = double.PositiveInfinity;
            RejectWrite("normal Infinity", w, "not finite");
            w = ValidData(); w.Centers[0][0] = double.NaN;
            RejectWrite("center NaN", w, "not finite");
            w = ValidData(); w.Vertices[0][0] = 1e300;  // finite double,
            RejectWrite("vertex overflowing single precision", w,
                        "not finite at the stored single precision");
            w = ValidData(); w.VertexDouble = true; w.Vertices[0][0] = 1e300;
            string bigPath = PathFor("write big double vertex");
            PlexFile.Write(bigPath, w);
            Check("writer accepts 1e300 at double precision",
                  PlexFile.Read(bigPath).Vertices[0][0] == 1e300);
            w = ValidData(); w.Normals[0] = new[] { 0.0, 0.0 };
            RejectWrite("zero normal", w, "zero vector");
            w = ValidData(); w.Normals[0] = new[] { 1e-50, 0.0 };
            RejectWrite("normal underflowing to zero in single", w,
                        "zero vector at the stored precision");
            w = ValidData(); w.NormalDouble = true;
            w.Normals[0] = new[] { 1e-50, 0.0 };
            string tinyPath = PathFor("write tiny double normal");
            PlexFile.Write(tinyPath, w);
            Check("writer accepts 1e-50 normal at double precision",
                  PlexFile.Read(tinyPath).Normals[0][0] == 1e-50);
            w = ValidData();
            w.UnknownChunks.Add(("abc", new byte[] { 1 }));
            RejectWrite("unknown type 3 characters", w,
                        "4 printable ASCII");
            w = ValidData();
            w.UnknownChunks.Add(("abcde", new byte[] { 1 }));
            RejectWrite("unknown type 5 characters", w,
                        "4 printable ASCII");
            w = ValidData();
            w.UnknownChunks.Add(("ab\tc", new byte[] { 1 }));
            RejectWrite("unknown type with tab", w, "4 printable ASCII");
            w = ValidData();
            w.UnknownChunks.Add(("META", new byte[] { 1 }));
            RejectWrite("unknown type colliding with META", w,
                        "standard chunk type");
            w = ValidData();
            w.UnknownChunks.Add(("xtra", null));
            RejectWrite("unknown null payload", w, "null payload");
            RejectWrite("extra unknown colliding with FACE", ValidData(),
                        "standard chunk type",
                        extraUnknown: new List<(string, byte[])>
                            { ("FACE", new byte[] { 1 }) });
            w = ValidData(); w.SoftwareName = "\uD800";
            RejectWrite("software name unpaired surrogate", w,
                        "not encodable as UTF-8");
            RejectWrite("null chunk order entry", ValidData(),
                        "null entry",
                        chunkOrder: new List<string> { "META", null });
            RejectWrite("chunk order lists META twice", ValidData(),
                        "lists META twice",
                        chunkOrder: new List<string> { "META", "META" });
            RejectWrite("null data", null, "data is null");

            // Writer defaults: fresh PlexData carries 0 / "" and the
            // written file reads back with those values.
            w = ValidData();
            w.CreationTime = 0; w.ModifiedTime = 0; w.SoftwareName = null;
            string defaultsPath = PathFor("write defaults");
            PlexFile.Write(defaultsPath, w);
            var defaultsBack = PlexFile.Read(defaultsPath);
            Check("writer defaults read back as 0 / empty",
                  defaultsBack.CreationTime == 0 &&
                  defaultsBack.ModifiedTime == 0 &&
                  defaultsBack.SoftwareName == "");
            Check("fresh PlexData defaults are 0 / empty",
                  new PlexData().CreationTime == 0 &&
                  new PlexData().ModifiedTime == 0 &&
                  new PlexData().SoftwareName == "");

            // Centers omitted on request even when present in data.
            string noCentersPath = PathFor("write no centers");
            PlexFile.Write(noCentersPath, ValidData(),
                           includeCenters: false);
            Check("includeCenters=false writes no CENT chunk",
                  !ChunkTypesInFile(noCentersPath).Contains("CENT") &&
                  PlexFile.Read(noCentersPath).CentersComputed);

            Console.WriteLine($"\n{passed}/{passed + failed} passed");
            return failed == 0 ? 0 : 1;
        }
    }
}
