# Unity `.unity3d` format notes

Working notes on the `.unity3d` bundle container (sections 1–7) and `SerializedFile` / TypeTree formats (section 9). Items marked `[verify]` still need confirmation against real bundles.

## 0. Conventions

Notes are based on observed bundle bytes, public documentation and the original web player runtimes, cross-checked against the reference projects in section 11.

- `u8`, `u16`, `u32`, `u64`: unsigned integers. `i32`, `i64`: signed two's complement integers.
- `BE` / `LE`: big-endian / little-endian byte order.
- `C-string`: non-zero bytes followed by `0x00` (the terminator counts toward byte length).
- `[verify]`: not yet confirmed against a real sample bundle.
- All offsets are from the start of the file unless noted otherwise.

### Endianness gotchas

| Field | Byte order |
|---|---|
| Legacy header fields (section 2) | BE |
| UnityFS header fields (section 3) | BE |
| BlocksInfo and directory fields (section 4) | BE |
| Per-block flags (section 4.2) | BE |
| Legacy UnityWeb 8-byte uncompressed-size field (section 2.4) | **LE** |
| LZMA property dictionary size (inside the 5-byte properties) | **LE** |
| LZ4 / LZ4HC block internals | Little-endian (container does not reorder) |

---

## 1. Overview and signature dispatch

### 1.1 Signatures

Each bundle begins with a null-terminated ASCII signature:

| Signature | Meaning |
|---|---|
| `UnityWeb` | Web-player bundle. Payload is compressed (LZMA in legacy layout). |
| `UnityRaw` | Web-player bundle. Payload is uncompressed in legacy layout. |
| `UnityFS` | Modern bundle, block-based, multiple compression types. |

The signature is a C-string, so it is `8 + 1` bytes for `UnityWeb`, `8 + 1`
for `UnityRaw`, and `7 + 1` for `UnityFS`. Read it as a C-string, not as a
fixed-width field. Anything that does not match one of these three names is
rejected.

### 1.2 Version dispatch

The dispatch rules are evaluated in this order:

1. If the signature is `UnityFS`, use the **UnityFS layout** (section 3),
   whatever the version field says.
2. Otherwise, if the version field is **>= 6** (signature `UnityWeb` or
   `UnityRaw`), use the **UnityFS layout**.
3. Otherwise (signature `UnityWeb` or `UnityRaw`, version **1 to 5**), use the
   **Legacy layout** (section 2).

Other version values (0, or anything above the highest value a reader has
been tested against) should produce a clear "unsupported version" error. Do
not guess a layout.

The version field sits right after the signature in both layouts, so a reader
can read the signature, then the version, before choosing a path.

### 1.3 Decision summary

```
signature == "UnityFS"                        -> UnityFS layout
signature in {"UnityWeb","UnityRaw"}:
    version >= 6                              -> UnityFS layout
    1 <= version <= 5                         -> Legacy layout
otherwise                                     -> reject
```

---

## 2. Legacy layout: `UnityWeb` / `UnityRaw`, versions 1 to 5

### 2.1 Header field order

Fields appear in this exact order. Fields marked "(v>=N)" are present only
when the version is at least N.

| # | Field | Type | Notes |
|---|---|---|---|
| 1 | signature | C-string | `UnityWeb` or `UnityRaw` |
| 2 | version | u32 BE | 1..5 for this layout |
| 3 | unityVersion | C-string | Engine version string, e.g. `3.x.x` |
| 4 | unityRevision | C-string | Build revision, e.g. `3.5.0f5` |
| 5 | hash | 16 bytes (v>=4) | Content hash. Not needed to decode. |
| 6 | crc | u32 BE (v>=4) | Checksum. Its covered range is not defined here. Informational. |
| 7 | minimumStreamedBytes | u32 BE | Streaming hint for the runtime. |
| 8 | headerSize | u32 BE | Byte offset at which the payload begins. |
| 9 | numberOfLevelsToDownloadBeforeStreaming | u32 BE | Streaming hint. |
| 10 | levelCount | i32 BE | Number of level entries that follow. Negative is invalid. |
| 11 | levels | `levelCount` x (compressedSize u32 BE, uncompressedSize u32 BE) | Level size table (section 2.2). |
| 12 | completeFileSize | u32 BE (v>=2) | Total size of the complete file. |
| 13 | fileInfoHeaderSize | u32 BE (v>=3) | Size of the uncompressed directory header (section 2.5). |

After the last field, the reader seeks to `headerSize`. Bytes between the end
of the header and `headerSize` are padding and are not used.

Fixed-size portion sizes, for sanity checks:

- Version 1: header ends after `levels` (no completeFileSize, no
  fileInfoHeaderSize, no hash/crc).
- Version 2: header adds completeFileSize (4 bytes).
- Version 3..5: header adds fileInfoHeaderSize (4 bytes); version >= 4 also
  adds 20 bytes (hash + crc) before minimumStreamedBytes.

### 2.2 Level size table

`levelCount` pairs of `(compressedEnd, uncompressedEnd)` are read in order,
8 bytes per entry (u32 BE each). Each entry is a cumulative checkpoint, not a
per-level size: both values are offsets measured from the start of the payload.
The first entry marks where the first level ends; each later entry marks where
that level ends. The last entry equals the full compressed and uncompressed
totals of the payload. Do not add the entries together. Confirmed on real
`UnityWeb` samples with 4 levels (angry-bots) and 26 levels (lego); see section 10.

`uwp inspect` prints these entries as-is under the "Level Checkpoints" heading
and does not sum them.

Validation:

- `levelCount` must be in a plausible range (reject values that would make the
  table extend past `headerSize`).
- The header table must not extend past `headerSize`.
- `headerSize` must be `<=` the file length.

### 2.3 Payload

Payload begins at `headerSize`.

- **UnityRaw**: the payload is a plain byte stream. It holds the directory
  header followed by file data.
- **UnityWeb**: the payload is a single LZMA stream. It must be decompressed
  before any directory or file access (section 2.4).

### 2.4 UnityWeb LZMA stream header

A `UnityWeb` payload starts with a **13-byte header** that is not the same as
the UnityFS LZMA block format:

| Offset in payload | Size | Field | Byte order |
|---|---|---|---|
| 0 | 5 | LZMA properties (lc/lp/pb byte + 4-byte dictionary size) | Dictionary size is LE |
| 5 | 8 | Uncompressed size | **LE** |
| 13 | rest | Raw LZMA-compressed stream | n/a |

Decoding:

1. Read the 5 property bytes and configure the LZMA decoder.
2. Read the 8-byte little-endian uncompressed size. Treat `0xFFFF_FFFF_FFFF_FFFF`
   as "size unknown" and decode until the stream's end marker.
3. Decode the rest of the payload as a raw LZMA stream.
4. Check the decoded length against the uncompressed total from the level
   table (section 2.2). A mismatch means a corrupt file or a wrong assumption
   about the level table. `[verify]`

Note the contrast with section 4.4: UnityWeb carries the 8-byte size in its
own stream header, and UnityFS does not.

### 2.5 Decompressed directory table (legacy)

Once the payload is decompressed (or read as-is for `UnityRaw`), the start of
the stream holds the directory:

| Field | Type | Notes |
|---|---|---|
| nodeCount | i32 BE | Number of file entries. Negative is invalid. |
| nodes | `nodeCount` entries | See below. |

Each node entry:

| Field | Type | Notes |
|---|---|---|
| path | C-string | UTF-8 in principle. ASCII in practice. |
| offset | u32 BE | Relative to the **start of the decompressed stream**. |
| size | u32 BE | Length of the file's bytes. |

Version differences:

- **Version 1 and 2**: there is no fileInfoHeaderSize field. The directory is
  read from the start of the decompressed stream, and the reader works out the
  directory's extent by walking the nodes. `[verify]`
- **Version 3 and up**: `fileInfoHeaderSize` gives the size of the directory
  header. File data begins after it. Use the field to bound the directory
  walk and to validate that offsets do not point inside the directory. `[verify]`

Validation for every node:

- `offset + size <= decompressedLength`, using 64-bit arithmetic.
- `offset >= fileInfoHeaderSize` for v3+ (file data must not overlap the
  directory). `[verify]`
- The path must be terminated before the end of the stream.

### 2.6 Path handling

Paths come from the bundle and are untrusted. Before a consumer uses a path to
write a file, it must:

- reject absolute paths (leading `/` or a drive letter);
- reject any component equal to `..`;
- reject embedded NUL bytes (impossible for a C-string, but check it anyway);
- normalize separators to `/`;
- decide what to do with duplicate paths (report it; do not silently
  overwrite).

The container reader returns the raw path. Sanitization belongs to the
extraction layer, but the container reader must never write files itself.

---

## 3. UnityFS layout (and `UnityWeb`/`UnityRaw` version >= 6)

### 3.1 Header

| # | Field | Type | Notes |
|---|---|---|---|
| 1 | signature | C-string | `UnityFS`, or `UnityWeb`/`UnityRaw` with version >= 6 |
| 2 | version | u32 BE | 6, 7, and later |
| 3 | unityVersion | C-string | |
| 4 | unityRevision | C-string | |
| 5 | size | i64 BE | Total bundle size in bytes. Should equal the file length. |
| 6 | compressedBlocksInfoSize | u32 BE | Size of the compressed BlocksInfo on disk. |
| 7 | uncompressedBlocksInfoSize | u32 BE | Size of the BlocksInfo after decompression. |
| 8 | flags | u32 BE | ArchiveFlags (section 3.2). |

The fixed-width fields after the two C-strings take 8 + 4 + 4 + 4 = 20
bytes. The reader locates the header end by summing the string lengths
(including their NUL terminators) plus those 20 bytes.

Validation:

- `size` equals the file length. Reject a mismatch, or accept it only with an
  explicit "truncated/extended file" warning.
- `compressedBlocksInfoSize` and `uncompressedBlocksInfoSize` are positive
  (or zero only when the blocks info is absent, which this spec does not
  cover).
- With no compression, `compressedBlocksInfoSize == uncompressedBlocksInfoSize`.

### 3.1a UnityWeb/UnityRaw version 6 header padding byte

When the signature is `UnityWeb` or `UnityRaw` and the version is 6, one
padding byte follows the `flags` field, immediately before BlocksInfo
(including when `BlocksInfoAtTheEnd` is set, where it shifts the start of the
data blocks). `UnityFS` does not write this byte.

Confirmed on a real `UnityWeb` v6 bundle (`5.3.3f1`, LEGO DC Comics
Superheroes: Mighty Micros, `flags = 0x143`): the header fields end at offset
47, byte 47 is `0x00`, and the LZ4HC BlocksInfo starts at offset 48. Reading
BlocksInfo at 47 feeds the padding byte to the LZ4 decoder, which reports
`decoded -1`. This is not 16-byte alignment: the byte is a fixed one-byte pad,
so a nonzero value there must still be skipped.

### 3.2 ArchiveFlags bitmask

| Mask | Name | Meaning |
|---|---|---|
| `0x3F` | CompressionTypeMask | Compression of the **BlocksInfo** blob: 0 = None, 1 = LZMA, 2 = LZ4, 3 = LZ4HC, 4 = LZHAM (unsupported). Values 5..63 are reserved. |
| `0x40` | BlocksAndDirectoryInfoCombined | The directory table lives inside the decompressed BlocksInfo stream (section 4.3). |
| `0x80` | BlocksInfoAtTheEnd | BlocksInfo is at the end of the file, not right after the header. |
| `0x100` | OldWebPluginCompatibility | Set on bundles built with web-plugin compatibility. See section 3.5. |
| `0x200` | BlockInfoNeedPaddingAtStart | Data blocks start on a 16-byte boundary after BlocksInfo. See section 3.4. |

Flag handling:

- Compression is read from the low 6 bits only. `flags & 0x3F`.
- Unknown bits outside the masks above should be logged and ignored, not
  rejected, unless they change the layout you have implemented.
- LZHAM (`4`) is recognized and rejected with an "unsupported compression"
  error.

### 3.3 Where BlocksInfo and the data blocks sit

Let `H` be the header end: the offset just after the `flags` field. For
`UnityWeb`/`UnityRaw` version 6, add the one padding byte from section 3.1a
first, so BlocksInfo and the data blocks start at `H + 1`.

Some layout rules depend on the version. This spec states the common rules
and marks the ones that still need sample confirmation.

**Case A: `BlocksInfoAtTheEnd` (0x80) set.**

- BlocksInfo occupies `[size - compressedBlocksInfoSize, size)`. The reader
  seeks to that offset to read it.
- Data blocks start right after the header. Round up to 16 bytes if
  `version >= 7` or `0x200` is set. `[verify]`
- The data blocks then run contiguously until `size - compressedBlocksInfoSize`.

**Case B: `BlocksInfoAtTheEnd` (0x80) clear.**

- BlocksInfo starts at `H`. For `version >= 7`, round `H` up to a 16-byte
  boundary first. `[verify]`
- Data blocks begin right after BlocksInfo. If `0x200` is set, round that
  position up to 16 bytes. `[verify]`
- Blocks run contiguously to the end of the file.

Summary table:

| Case | BlocksInfo at | Data blocks start | 16-byte alignment (v>=7 / 0x200) |
|---|---|---|---|
| 0x80 set | `size - compressedBlocksInfoSize` | `H` | v>=7 or 0x200 rounds `H` up `[verify]` |
| 0x80 clear | `H` (v>=7: aligned) | after BlocksInfo | 0x200 rounds the data start up `[verify]` |

The alignment rule is the most error-prone part of the container. Write tests
for both cases, for v6 and v7, and for flags with and without `0x200`, before
trusting any offset.

### 3.4 BlockInfoNeedPaddingAtStart (0x200)

When `0x200` is set, the reader aligns the start of the data blocks to a
16-byte boundary after BlocksInfo (in Case B) or after the header (in Case
A). Padding bytes are skipped, not read. `[verify]` against samples that set
the flag, because the exact padding rule is not fully confirmed.

### 3.5 OldWebPluginCompatibility (0x100)

This flag marks bundles produced in the compatibility mode the old web player
used. The reader should accept it and log it. The spec does not assume any
layout change from it, because none has been confirmed from the samples.
`[verify]`. If a sample sets 0x100 and fails to parse under the rules above,
record the sample and the observed offsets in this section.

### 3.6 Reading BlocksInfo

1. Seek to the BlocksInfo offset (section 3.3).
2. Read `compressedBlocksInfoSize` bytes.
3. Decompress them with the codec in `flags & 0x3F` (section 4.4). The result
   must be exactly `uncompressedBlocksInfoSize` bytes. Anything else is an
   error.
4. Parse the decompressed bytes as described in section 4.

BlocksInfo itself is always decoded as a single chunk. The storage blocks it
describes are decoded separately (section 5).

---

## 4. BlocksInfo structure

### 4.1 Layout (after decompression)

| Field | Type | Notes |
|---|---|---|
| uncompressedDataHash | 16 bytes | Hash of the uncompressed data. Not required to decode. |
| blockCount | i32 BE | Number of storage blocks. Negative is invalid. |
| blocks | `blockCount` x 10 bytes | See 4.2. |
| nodeCount | i32 BE | Number of directory nodes. Negative is invalid. |
| nodes | `nodeCount` entries | See 4.3. |

The directory (nodes) is part of the same decompressed stream when
`BlocksAndDirectoryInfoCombined` (0x40) is set. This spec assumes that setting
for the layout above. For bundles where 0x40 is clear, the directory may be
stored separately; that case is not yet specified (`[verify]` on samples).

### 4.2 Storage block entry (10 bytes, all BE)

| Offset | Size | Field | Notes |
|---|---|---|---|
| 0 | 4 | uncompressedSize | Decoded size of this block, u32 BE. |
| 4 | 4 | compressedSize | On-disk size of this block, u32 BE. |
| 8 | 2 | flags | u16 BE. |

Flags of a storage block:

| Mask | Meaning |
|---|---|
| `0x003F` | Compression type of this block: same codes as section 3.2 (0 = None, 1 = LZMA, 2 = LZ4, 3 = LZ4HC, 4 = LZHAM unsupported). |
| `0x0040` | Streamed-data block marker. Informational for this spec. |
| other bits | Reserved. Log and ignore. |

Each block may use a different codec, so decoding must look at each block's
own flags, not the archive-level flags. Only BlocksInfo uses the archive-level
compression code.

### 4.3 Directory node entry

| Field | Type | Notes |
|---|---|---|
| offset | i64 BE | Logical offset in the **concatenated decompressed block stream** (section 5.3). |
| size | i64 BE | Length of the node's data in bytes. |
| flags | u32 BE | Node flags (below). |
| path | C-string | Node path, as sanitized per section 2.6. |

Node flags seen in practice:

| Mask | Meaning |
|---|---|
| `0x04` | Node is a serialized (SerializedFile) asset file. `[verify]` against samples. |
| other bits | Not interpreted by this spec. |

Node entries are variable-length because of the path. Read the fixed 20 bytes
(offset, size, flags), then the path up to its NUL.

### 4.4 Compression of BlocksInfo

BlocksInfo is compressed with the archive-level codec (`flags & 0x3F`). Its
compressed bytes are:

- LZMA: the **UnityFS LZMA form** from section 5.1 (5-byte properties, then the
  raw LZMA stream, no size field).
- LZ4 / LZ4HC: the LZ4 block format (section 5.2), decoded with
  `compressedBlocksInfoSize` in and `uncompressedBlocksInfoSize` out.
- None: the bytes are stored as-is.

Note that BlocksInfo's LZMA uses the UnityFS form, not the legacy 13-byte
UnityWeb header in section 2.4.

---

## 5. Storage block decompression

### 5.1 LZMA (UnityFS form)

A UnityFS LZMA block (both in BlocksInfo and in data blocks) is:

| Offset | Size | Field |
|---|---|---|
| 0 | 5 | LZMA properties (lc/lp/pb byte + 4-byte dictionary size, LE) |
| 5 | rest | Raw LZMA-compressed stream |

**There is no 8-byte uncompressed-size field.** The decoder gets the decoded
length from the storage block table: `uncompressedSize` for a data block, or
`uncompressedBlocksInfoSize` for BlocksInfo. Decode until that many bytes are
produced. Then check that the input is consumed correctly (an end marker, or
exactly the input length, depending on the encoder). Do not read an 8-byte
size from the stream: that is the legacy UnityWeb form (section 2.4), and
reading it here consumes real compressed data.

### 5.2 LZ4 and LZ4HC

LZ4 and LZ4HC blocks use the **LZ4 block format** (not the frame format).
Decoders are given `compressedSize` and `uncompressedSize` from the table.
LZ4HC differs only in how it was compressed; decoding is the same. Validate
that the decoded length equals `uncompressedSize`.

### 5.3 Multi-block files and the logical stream

Data blocks decode in table order, and their outputs concatenate into one
**logical stream**:

```
logical offset 0                                   logical end = sum(uncompressedSize)
|-- block 0 --|-- block 1 --|-- block 2 --|-- ... --|
```

Prefix sums give each block's logical start:
`start[i] = sum(uncompressedSize[0..i-1])`.

A directory node's `(offset, size)` is a range in this logical stream. It
may:

- sit inside one block;
- start in one block and end in the next, or span several blocks;
- start exactly at a block boundary.

To read a node's bytes: locate the block that contains `offset` (binary search
on the prefix sums), then copy bytes from that block, continuing into the
following blocks until `size` bytes are gathered. Decode each block at most
once and cache the result if a large node touches it several times.

Validation:

- The sum of all `uncompressedSize` values equals the logical length the
  directory expects. Reject the file on mismatch.
- `offset >= 0`, `size >= 0`, and `offset + size <= logicalLength`. Compute
  the sum with overflow checks (64-bit).
- A zero-length node is valid and reads as empty.

### 5.4 Block-level validation

- `compressedSize` and `uncompressedSize` are checked against the file for
  data blocks: the block's on-disk range must stay inside the file.
- For codec None, `compressedSize == uncompressedSize`.
- Defensive recommendation (not a format rule): if a block's
  `compressedSize == uncompressedSize` and its codec is not None, the reader
  should try the declared codec first, and only treat the block as raw if
  decoding fails and the raw bytes match the expected size. `[verify]` how
  often this case occurs.

---

## 6. Reader algorithm (summary)

1. Read the signature (C-string) and version (u32 BE).
2. Pick the layout (section 1.2).
3. Legacy layout: parse section 2; for `UnityWeb`, decode the 13-byte header
   and LZMA payload; parse the directory (section 2.5); validate and emit
   entries.
4. UnityFS layout: parse section 3.1; compute the BlocksInfo location
   (section 3.3); read and decode BlocksInfo (section 3.6); parse section 4;
   build the logical-stream prefix sums (section 5.3); validate; emit entries.
5. For extraction: read each node's bytes from the logical stream (section 5.3),
   sanitize the path (section 2.6), and write only inside the chosen output
   directory.

The container reader should be usable on its own, with no game or engine
code. Its output is a list of `(path, flags, bytes-reader)` entries, plus the
header metadata.

---

## 7. Edge cases and error policy

| Case | Policy |
|---|---|
| Unknown signature | Reject. |
| Version 0, or unknown high version | Reject with "unsupported version". |
| `size` field differs from file length | Reject, or accept with a warning if the caller opts in. |
| Negative counts (`levelCount`, `blockCount`, `nodeCount`) | Reject. |
| Table runs past its container | Reject. |
| Compression code 4 (LZHAM) | Reject with "unsupported compression". |
| Compression code 5..63 | Reject with "unknown compression". |
| Decoded length mismatch | Reject. Do not return partial data as valid. |
| Node range past logical end | Reject that node; report it; keep other nodes readable if the directory itself is sound. |
| Duplicate paths | Report. Do not silently overwrite. |
| Path traversal (`..`, absolute) | Sanitize at extraction, never at read time. |
| Zero-size block or node | Valid. Yields empty data. |
| Unknown flag bits | Log and ignore. |
| Padding bytes between header and data | Skip; do not read them as data. |

---

## 8. Contents of a typical bundle

These are working expectations, not guarantees, except where marked confirmed.

- `mainData`: the global managers (TagManager, InputManager, ResourceManager) **and the
  build's first scene**. Confirmed on angry-bots (3.4.1f5: DemoControl bootstrap scene),
  paper-moon (2.5.1f5: overlay/bootstrap scene with 9 roots) and tron (2.6.1f3: Preloader
  bootstrap scene).
- `level0`, `level1`, ...: the build's following scenes, one file per scene. Build scene N
  (N >= 1) lives in the file `level(N-1)`. Confirmed on the same three bundles: each
  bundle's legacy header `levelCount` equals 1 + the number of contiguous `levelN` files
  (angry-bots 4 = 1 + 3, paper-moon 11 = 1 + 10, tron 2 = 1 + 1).
- The legacy level checkpoint table (section 2.2) marks download units, not per-scene
  sizes: checkpoint 0 ends inside/after `mainData` (+ its `sharedassets0.assets`), and
  checkpoint 1 adds the `level0` file and its sharedassets. On paper-moon,
  `minimumStreamedBytes` equals checkpoint 0, so the first scene runs from `mainData`
  alone. This is the evidence that `mainData` holds build scene 0 and the `levelN` files
  hold scenes 1..N.
- `sharedAssets0.asset` / `sharedassetsN.assets`: assets shared per level.
- Managed (Mono) assemblies: the game's C# DLLs, when built with Mono.
- Streamed levels (`level0`, `level1`, ...): delivered as separate `.unity3d` downloads
  and loaded on demand.

Consequence for the runtime: `Application.LoadLevel(0)` loads the scene inside
`mainData`; `Application.LoadLevel(N)` for N >= 1 loads file `level(N-1)`. Legacy web
bundles do not store the editor scene names, so `Application.loadedLevelName` reports the
internal file name and `LoadLevel(string)` only accepts `mainData` and `levelN`.

The legacy header `levelCount` (section 2.1) counts the size-table entries and, in the sample
bundles, equals the number of serialized scene payloads including `mainData`: `angry-bots`
ships `mainData` + `level0`..`level2` with `levelCount` 4, `paper-moon` ships `mainData` +
`level0`..`level9` with `levelCount` 11. With `mainData` as build scene 0 (above), this is also
the number of scenes loadable by build index.

A Unity 3.5 single-scene build may ship its only scene under the player build name instead of
`mainData`/`levelN`: `i.cdn.turner.com .../village.unity3d` (3.5.7f6) contains
`BuildPlayer-village` and `BuildPlayer-village.sharedAssets`, with `levelCount` 1 and no
`mainData`. The reader accepts such files as level 0 only when their number matches the header
`levelCount`; a file whose name ends in `.assets`/`.sharedAssets` is never treated as a level.
`[verify]`: whether other builders use the same naming, and whether the header count always
includes `mainData`, needs more samples.

When a bundle's `mainData` is unreadable (corrupt or outside supported SerializedFile versions 5 to 22),
the loader reports the parse failure instead of a bare "no levels" error. Legacy Unity 2.x bundles
(`shadows.unity3d` 2.0.2f2 v5, `ff__big__beta...main.unity3d` 2.5.5b4 v7) are now supported (section 9.2).

The directory listing (section 2.5 or 4.3) is the source of truth for a given
bundle. Do not infer contents from these names alone.

---

## 9. Serialized side

Nodes flagged as serialized files (`0x04`, `[verify]`) hold Unity's
SerializedFile format, read by `src/Uwp.Formats/Serialized/`. The reader
handles format versions 5 to 22, legacy recursive and blob type trees, object
tables, and externals. Versions 5, 6, 7, 8 and 9 are checked against real bundles;
newer versions are written from documentation and still need samples.

All files seen so far carry type trees. If a sample without type trees turns
up, it will need a per-version type database (AssetRipper is the main reference
for cross-checking those).

### 9.1 TextMesh (class 102) serialized fields

Observed by reading class 102 objects of the testdata bundles with the shim's SerializedFile reader (no
external source). The union of keys seen: `m_GameObject` (PPtr), `m_Text` (string), `m_OffsetZ`,
`m_CharacterSize`, `m_LineSpacing`, `m_Anchor` (int16), `m_Alignment` (int16), `m_TabSize`, `m_FontSize`
(int32), `m_FontStyle` (int32), `m_Font` (PPtr), `m_Color` (color), `m_RichText` (bool). The BOXGAME
objects have no `m_Color` or `m_RichText`; they appear on objects from other bundles. Whether a missing
`m_Color` means "keep the shim default" is `[verify]`. The loader binds these in `BuiltinComponentFactory`.

**Packed colours (ColorRGBA, Unity 4.x).** 3.x type trees give `m_Color` as r/g/b/a float children. 4.x trees
(Highway Rally 4.2.1f4, Colossal Catastrophe 4.5.3f3) give one node `ColorRGBA m_Color` with a single child
`UInt32 rgba`. `ValueBinder.TryConvert` decodes that shape for every colour field. Evidence from a raw read of the
testdata bundles (424,040 packed values in 4.x bundles):

- Alpha is the top byte (bits 24 to 31). All 169 TextMesh colours in the 4.x bundles have `0xFF` there. The low
  byte is `0xFF` in only 46% of them, so alpha is not the low byte. Translucent values carry their alpha on top too:
  `0x5affffff` is white at about 35% (a ParticleSystem-class colour), `0x5c000000` is black at about 36%.
- Red is the low byte (bits 0 to 7), green is bits 8 to 15, and blue is bits 16 to 23 — matching the little-endian
  memory order `r, g, b, a`. Confirmed on two 4.x little-endian bundles:
  - *A Dance of Fire and Ice* (`ADanceofFireAndIce.unity3d`, Unity 4.5.2f1, format 9, `mainData`): `PlanetRed`
    (`TrailRenderer`, class 96, PathId 205) has `m_Colors.m_Color[0] = 0x6D0000FF` (raw LE bytes `FF 00 00 6D`) and
    `m_Color[1..3] = 0x750000FF` (`FF 00 00 75`) → `(255, 0, 0, 109/117)`; `PlanetBlue` (`TrailRenderer`, class 96,
    PathId 206) has `m_Colors.m_Color[0] = 0x6DFF0000` (raw LE bytes `00 00 FF 6D`) and `m_Color[1] = 0x75FF0000`
    (`00 00 FF 75`) → `(0, 0, 255, 109/117)`.
  - *Colossal Catastrophe* (`Release.unity3d`, Unity 4.5.3f3, `mainData`): `Fire` (`ParticleSystem`, class 198,
    PathId 1980) `ColorModule.gradient.maxGradient` keys are `0x0074F5FF` `(255, 245, 116, 0)` (pale yellow),
    `0xFF006FFF` `(255, 111, 0, 255)` (fiery orange), and `0x000000FF` `(255, 0, 0, 0)` (red). This also confirms
    the Colossal Catastrophe menu label `0xFF31C0FD` decodes to `(253, 192, 49, 255)` (gold).
- Other unknown colour shapes are reported as loader warnings (`ValueBinder.Set`), not skipped silently.

---

### 9.2 Unity 2.x SerializedFile layout (formats 5, 6, 7)

Evidence: `mainData` from three bundles. Shadows Demo (Unity 2.0.2f2, v5, 73954 bytes), Turner
`main.unity3d` (2.5.5b4, v7, 84519 bytes), Tropical Skiing (2.6.1f3, v6, 41171 bytes). Offsets are
file offsets in `mainData`.

Header (16 bytes, all u32 big-endian):

| Offset | Field | Shadows (v5) | Turner (v7) | Skiing (v6) |
|---|---|---|---|---|
| 0x00 | metadataSize | `0x0000b0f1` (45297) | `0x00008df7` (36343) | `0x00007dbe` (32190) |
| 0x04 | fileSize | `0x000120e2` (73954) | `0x00014a27` (84519) | `0x0000a0d3` (41171) |
| 0x08 | version | `5` | `7` | `6` |
| 0x0c | dataOffset | `0` | `0` | `0` |

There is no endianness byte or reserved field in the header (v9 and later only).

Data region: starts at 0x10 and runs to `fileSize - metadataSize`. Object `byteStart` values are
absolute, because dataOffset is 0. Object 1 (PlayerSettings, classId 129) starts at 0x10 in all three and
begins with the company and product names as length-prefixed strings, in the file's byte order
(shadows `00 00 00 12 "Unity Technologies"` big-endian; turner `06 00 00 00 "Grigon"` little-endian).
Objects are 8-byte aligned (shadows: 16, 96, 1296; turner: 16, 88, 936).

Metadata region, at `fileSize - metadataSize` (shadows 0x6ff1, turner 0xbc30, skiing 0x2315):

1. Endianness byte: shadows `01` (big-endian), turner `00` and skiing `00` (little-endian). Non-zero means big-endian.
2. Type count, i32 in the file's byte order (shadows `00 00 00 2d` = 45; turner `29 00 00 00` = 41; skiing `29 00 00 00` = 41).
3. Types: classId i32, then a legacy recursive tree (no old type hash). Node: cstring type, cstring name, i32 byteSize, i32 index, i32 isArray, i32 version, i32 metaFlag, i32 childCount, then children. Root type is `MonoBehaviour`/`Base` for script types (shadows type 0 classId -384, turner -5, skiing -2).
4. bigIdEnabled i32, present in v7 to v13 (turner v7: 1; v8 to v13 [verify]). Absent in v5 and v6.
5. Object count i32, then records: pathId i32, byteStart u32, byteSize u32, typeId i32, classId u16 (v < 16), isDestroyed u16 (v < 11). Object `typeId` is a class id before v13, not a table index.
6. Externals: count i32, then per entry: empty cstring tempEmpty (v6+), guid 16 bytes, type i32, pathName cstring. Shadows has 23 externals, turner 26, skiing 22.
7. User information cstring (v5+), empty in all three.

Checked on shadows, and [verify] on turner and skiing: the last field ends
exactly at `fileSize` (zero slack). A reader that uses the layout above consumes
the whole metadata region.

**unityVersion string.** It is present from v8. Shadows (v5), turner (v7) and skiing (v6) have none,
and the type count follows the endianness byte directly. Angry-bots (v8, 3.4.1f5) and the 4.x samples
(v9) have one. The earlier reader gated the string at v7 or later. On the 2.5.5b4 file it consumed the
`29 00` (`)` plus NUL) as a one-character version string. The type count then read `00 00 fb ff` as
little-endian `0xFFFB0000` (-327680), which is the reported error. [verify] Whether
any v7 build writes a version string: UnityPy's `SerializedFile.py` reads `unityVersion` at
`version >= 7`, whereas no v7 sample with a string has been seen here. The reader handles both
v7 layouts by trying without the string first and accepting it only when metadata ends at `metadataEnd`
with zero slack, otherwise falling back to reading `unityVersion`.

**Targets.** targetPlatform is v8 or later, and bigIdEnabled is v7 to v13 (both unchanged).

**String alignment in v5 vs v6+ (issue #93).** Format 5 (Unity 2.0.2f2) does not use `kAlignBytesFlag`
(`0x4000`) on any node (0 of all TypeTree nodes in `shadows.unity3d` `mainData` and `sharedassets-1.assets`
set `0x4000`), and strings are **not** 4-byte padded after their character array:

- `mainData` `GameObject` (classId 1, PathId 82, 53 bytes): `m_Component` (28 bytes) + `UInt8 m_IsActive`
  (1) + `UInt32 m_Layer` (4) + `UInt16 m_Tag` (2) + `string m_Name` (`00 00 00 0e "UIInstructions"`, 18
  bytes, `meta=0x0` / `Array meta=0x1`) = 53 bytes (`53 % 4 == 1`), no trailing pad. An unconditional
  4-byte align after `string` threw `"Unexpected end of stream while aligning."` on the 68 of 80
  GameObjects whose payload size was not a multiple of 4.
- `mainData` `PlayerSettings` (classId 129, PathId 1, 78 bytes): `companyName` (`00 00 00 12 "Unity Technologies"`,
  22 bytes, `22 % 4 == 2`) is followed immediately at offset 22 by `productName` (`00 00 00 0b "Shadow Demo"`,
  15 bytes, ending at offset 37, `37 % 4 == 1`), followed immediately by `defaultScreenWidth` (`00 00 04 00`).
- From format 6 onward (confirmed across v6, v7, v8, and v9 samples in `testdata/`, including 2.1.0f5 v6,
  2.5.1f5 v6, 2.5.5b4 v7, 2.6.1f3 v6, 3.4.1f5 v8, and 4.3.4f1 v9), Unity sets `0x4000` on every `string`'s
  `Array` child (`meta=0x4001` / `0x4801`).
  Therefore `TypeTreeDeserializer` must not hardcode a 4-byte align for `string` and instead let the
  normal `MetaFlag & 0x4000` rule govern alignment. With that fix, all 393 objects in `shadows` `mainData`
  and all 143 objects in `sharedassets-1.assets` decode with exact byte consumption (0 errors, 0 under-reads).

### 9.3 Legacy ParticleAnimator TypeTree (class 12)

Evidence: the TypeTree of `sharedassets1.assets` in `www.kongregate.com__boxgame.unity3d` (SerializedFile format 8,
Unity 3.2.0f4), read from the node strings. The sample bundle is local only; the names below are the observed
serialized names. Field order after the `m_GameObject` PPtr:

| Serialized name | Type | Shim member |
|---|---|---|
| `Does Animate Color?` | bool | `doesAnimateColor` |
| `colorAnimation[0]` .. `[4]` | ColorRGBA (UInt32 `rgba`), five fixed slots | `colorAnimation` (Color[5]) |
| `worldRotationAxis` | Vector3f | `worldRotationAxis` |
| `localRotationAxis` | Vector3f | `localRotationAxis` |
| `sizeGrow` | float | `sizeGrow` |
| `rndForce` | Vector3f | `rndForce` |
| `force` | Vector3f | `force` |
| `damping` | float | `damping` |
| `stopSimulation` | bool | not in the shim |
| `autodestruct` | bool | `autodestruct` |

The packed `rgba` decoding is described in section 9.1. Simulation (forces, damping, size growth, colour keys,
autodestruct) is in `ParticleAnimator.StepParticle` and `ParticleRuntime` (issue #112 PR 1).

### 9.3b Legacy EllipsoidParticleEmitter TypeTree (class 15)

Evidence: `sharedassets1.assets` in `www.kongregate.com__boxgame.unity3d` (Unity 3.2.0f4), PathId 6272-6292 (21 objects).
Scripts access the emitter through `Component.particleEmitter` (e.g. `ParticleScript.Start` calls `Emit()`). The class
is hydrated as `UnityEngine.EllipsoidParticleEmitter` (PR 1 of #112 simulates it). Field order after the
`m_GameObject` PPtr, names read from the TypeTree nodes of the sample file (`m_GameObject` is the only PPtr; all others
are scalars or Vector3f):

| Serialized name | Type | Shim member |
|---|---|---|
| `m_Enabled` | bool | `enabled` |
| `m_Emit` | bool | `emit` |
| `minSize`, `maxSize` | float | `minSize`, `maxSize` |
| `minEnergy`, `maxEnergy` | float | `minEnergy`, `maxEnergy` |
| `minEmission`, `maxEmission` | float | `minEmission`, `maxEmission` |
| `worldVelocity`, `localVelocity`, `rndVelocity` | Vector3f | same names |
| `emitterVelocityScale` | float | `emitterVelocityScale` |
| `tangentVelocity` | Vector3f | `tangentVelocity` |
| `angularVelocity`, `rndAngularVelocity` | float | same names |
| `rndRotation` | bool | `rndRotation` |
| `Simulate in Worldspace?` | bool | `useWorldSpace` (the space in the name is literal) |
| `m_OneShot` | bool | `oneShot` |
| `m_Ellipsoid` | Vector3f | `ellipsoid` |
| `m_MinEmitterRange` | float | `minEmitterRange` |

### 9.3c Legacy ParticleRenderer TypeTree (class 26)

Evidence: the same `sharedassets1.assets` (BOXGAME, 3.2.0f4), PathId 8754-8774 (21 objects). `m_Materials` is a
PPtr array, `UV Animation` is a struct of three fields. Field order after the `m_GameObject` PPtr:

| Serialized name | Type | Shim member |
|---|---|---|
| `m_Enabled` | bool | `enabled` (Renderer) |
| `m_CastShadows`, `m_ReceiveShadows` | bool | `castShadows`, `receiveShadows` |
| `m_LightmapIndex`, `m_LightmapTilingOffset` | UInt8, Vector4f | not in the shim |
| `m_Materials` | PPtr&lt;Material&gt; array | `sharedMaterials` |
| `m_SubsetIndices`, `m_StaticBatchRoot` | UInt32 array, PPtr | not in the shim |
| `m_CameraVelocityScale` | float | `cameraVelocityScale` |
| `m_StretchParticles` | int | `particleRenderMode` (int to enum; UNVERIFIED that 0..4 map to Billboard..Mesh in order) |
| `m_LengthScale`, `m_VelocityScale`, `m_MaxParticleSize` | float | `lengthScale`, `velocityScale`, `maxParticleSize` |
| `UV Animation` `x Tile`, `y Tile` | int | `uvAnimationXTile`, `uvAnimationYTile` |
| `UV Animation` `cycles` | float | `uvAnimationCycles` |

Drawing (issue #112 PR 2, `Uwp.Backend.SilkGL` `ParticleDrawList`): Billboard and Stretch modes are drawn, and
HorizontalBillboard, VerticalBillboard and Mesh are drawn as Billboard. BOXGAME's particle renderers reference their
material as an external PPtr (`m_FileID` 2, `m_PathID` 10301, an engine built-in the bundle does not carry), so the
loader resolves it to null and the renderer draws with the default particle material (alpha blended, white).

### 9.3d Built-in visual-effect components

Fields below follow the observed TypeTrees, not the script property spelling.

| Class | Evidence | Fields |
|---|---|---|
| Skybox (45) | Deep Sea Explorer, 4.6.4f1, `level3` PathId 127 | `m_Enabled`, `m_CustomSkybox` (PPtr to Material); camera-local material takes precedence over `RenderSettings.m_SkyboxMaterial`. |
| TrailRenderer (96) | Transportinators, `level5` PathId 4170; Hero Factory The Movie Game, 3.3.0f4, `sharedassets3.assets` PathId 812 | Renderer material PPtr array, plus `m_Time`, `m_StartWidth`, `m_EndWidth`, `m_MinVertexDistance`, `m_Autodestruct`. `m_Colors` holds `m_Color[0]` through `m_Color[4]` (packed RGBA). |
| Projector (119) | Transportinators, `level17` PathId 5024 | `m_Enabled`, `m_NearClipPlane`, `m_FarClipPlane`, `m_FieldOfView`, `m_AspectRatio`, `m_Orthographic`, `m_OrthographicSize`, `m_Material`, `m_IgnoreLayers.m_Bits`. |
| Halo (122) | Slender Space, 4.0.1f2, `level0` PathId 18116 | `m_Enabled`, `m_Color`, `m_Size`. |
| LensFlare (123) | Rally Point 4, 4.5.2f1, `resources.assets` PathId 24431 | `m_Enabled`, `m_Flare` (PPtr to class 121), `m_Color`, `m_Brightness`, `m_FadeSpeed`, `m_Directional`, `m_IgnoreLayers.m_Bits`. |

Shuriken field inventory for a follow-up: Sugar Rush Speedway (`sharedassets0.assets` PathId 4190,
3.5.0f5) and Rally Point 4 (`resources.assets` PathId 24437, 4.5.2f1) store duration as `lengthInSec`,
space as `moveWithTransform`, and have top-level `looping`, `startDelay`, `speed`, `randomSeed` and `playOnAwake`.
`InitialModule` holds start curves, `startColor`, `gravityModifier` and `maxNumParticles`. Scalar curves use
`scalar`, `minCurve`/`maxCurve` and `minMaxState`; the two-constant examples store one normalized key in each
curve. `EmissionModule` has `m_Type`, `rate`, and four `cntN`/`timeN` burst slots selected by `m_BurstCount`.
`ShapeModule` has `type`, `radius`, `angle`, `boxX/Y/Z` and, in the 4.5 sample, `length`.
`SizeModule.curve` uses the same curve encoding; `ColorModule.gradient` uses independent UInt16 `ctimeN` and
`atimeN` tracks over packed `keyN` colours. Class 199 has the usual `m_Materials` and adds `m_RenderMode`,
`m_MaxParticleSize`, and camera velocity, velocity, and length scale fields.

### 9.3e Skinning and legacy AnimationClip data (class 137 / 43 / 74)

Evidence: `sharedassets1.assets` in `www.kongregate.com__boxgame.unity3d` (Unity 3.2.0f4).

`SkinnedMeshRenderer` (class 137, PathId 12043, GameObject `Cube.001`) serializes, after the usual Renderer fields:

| Serialized name | Type | Shim member |
|---|---|---|
| `m_Mesh` | PPtr&lt;Mesh&gt; | `sharedMesh` |
| `m_RootBone` | PPtr&lt;Transform&gt; | `rootBone` |
| `m_Bones` | PPtr&lt;Transform&gt; array (22 entries here) | `bones` |
| `m_Quality` | int | not in the shim |
| `m_UpdateWhenOffscreen` | bool | `updateWhenOffscreen` |

The bone array order is the index space of every `BoneWeight`: entries that do not resolve stay as null slots,
never dropped.

A legacy `Mesh` (no `m_VertexData`) stores skinning as two flat arrays next to `m_Vertices`:

- `m_BindPose`: `Matrix4x4f` array, one per bone, one float per cell named `e<row><col>` (`e03`/`e13`/`e23` are the
  translation). 22 entries for the BOXGAME player.
- `m_Skin`: `BoneInfluence` array, one per vertex (487 here), each with `weight[0..3]` (float) and
  `boneIndex[0..3]` (int). This is the legacy form of `BoneWeight`.

Skin matrix per bone: `renderer.worldToLocalMatrix * bone.localToWorldMatrix * bindposes[i]`; a vertex is the
weight-normalized sum of its four influences. When the serialized hierarchy equals the bind pose the matrix is
identity (verified on BOXGAME's player), so a mesh is drawn unchanged in its rest pose only when no bones are usable.

A legacy `AnimationClip` (class 74) stores its curves at top level, not in `m_ClipBindingConstant`:

| Serialized name | Contents |
|---|---|
| `m_RotationCurves` | `QuaternionCurve { curve: AnimationCurve, path }`; keyframes `time` + `value` (Quaternionf) + `inSlope`/`outSlope` (Quaternionf) |
| `m_PositionCurves` | `Vector3Curve`, same shape with Vector3f values |
| `m_ScaleCurves` | `Vector3Curve`, same shape |
| `m_FloatCurves` | non-transform properties (`path`, `attribute`, `classID`); not decoded yet |
| `m_SampleRate`, `m_WrapMode`, `m_Events` | frame rate, wrap mode, clip events |

`path` is relative to the Transform carrying the `Animation` component (`Armature/HoldAll_bone/...` in BOXGAME).
Each quaternion or vector curve is split into one float curve per component (`m_LocalRotation.x` ... ), the property
naming the shim's evaluator samples.

Modern meshes keep weights in `m_VertexData`/`m_CompressedMesh` (`m_Weights`, `m_BoneIndices`); those channels are
not decoded, so such a mesh loads with no bone weights and is drawn in rest pose. `m_BindPose` is top level in both
layouts and is decoded.


---

### 9.3e Unity 4.5 sprite and 2D component type trees

Observed in Nitrome 8bitdoves, Nite Nite and Rockitty 9 Lives (`4.5.0f6`),
A Dance of Fire and Ice and Soccer Physics (`4.5.2f1`), and Age of Speed Underworld (`4.5.5p5`).
Counts are serialized objects across all entries, including prefabs and later levels.

| Bundle | SpriteRenderer (212) | Sprite (213) | Rigidbody2D (50) | Box (61) | Circle (58) | Polygon (60) |
|---|---:|---:|---:|---:|---:|---:|
| 8bitdoves | 119 | 347 | 4 | 9 | 1 | 5 |
| Nite Nite | 26 | 149 | 6 | 4 | 6 | 0 |
| Rockitty 9 Lives | 19 | 137 | 0 | 0 | 0 | 0 |
| A Dance of Fire and Ice | 20 | 14 | 0 | 7 | 0 | 0 |
| Soccer Physics | 0 | 0 | 41 | 59 | 12 | 35 |
| Age of Speed Underworld | 885 | 191 | 0 | 127 | 0 | 0 |

- `SpriteRenderer`: `m_Sprite` and `m_Materials` PPtrs, `m_Enabled`, float `m_Color`, unsigned
  `m_SortingLayerID`, signed 16-bit `m_SortingOrder`; no flip fields. `TagManager` (78) stores
  `m_SortingLayers[]` as `{name,userID,uniqueID}`. `uniqueID` matches the renderer's ID; the
  implementation uses array order, not numeric ID order. E.g. 8bitdoves stores `Background`
  (`3952356333`) before `Default` (`0`). Several renderers point to path `10754` in
  `library/unity default resources`; the player maps this to its `Sprites-Default` fallback.
- `Sprite`: `m_Rect`, `m_Offset`, `m_Border`, `m_PixelsToUnits`, `m_Extrude` and `m_RD`.
  The latter has `texture` (Texture2D PPtr), `vertices[].pos`, `indices[]` (UInt16),
  `textureRect`, `textureRectOffset`, `settingsRaw` and `uvTransform`. In 8bitdoves,
  `cloud_platfrom3` has a 52x50 rect, `m_Offset=(-26,25)` and local vertices spanning
  `[0,.52] x [-.50,0]`; the pixel pivot is therefore the rect center plus `m_Offset`.
  In A Dance of Fire and Ice, `planets_0` has a lower-left texture rect position of
  `(2.919355,905.97314)`, local lower-left `(-.42,-.42)`, and `uvTransform=(97.31183,43.79032,97.31183,946.8441)`.
  Applying `(local.x*x+y, local.y*z+w)` reproduces the non-zero atlas position; texture dimensions
  then normalize to UVs. All six samples use the same observed 4.5 field names for classes they contain.
- `Rigidbody2D`: `m_Mass`, `m_LinearDrag`, `m_AngularDrag`, `m_GravityScale`, `m_FixedAngle`,
  `m_IsKinematic`, `m_Interpolate`, `m_SleepingMode`, `m_CollisionDetection`.
  Colliders share `m_Enabled`, `m_Material`, `m_IsTrigger`; Box adds `m_Size`/`m_Center`, Circle adds
  `m_Radius`/`m_Center`, Polygon adds `m_Poly.m_Paths` (nested vector of Vector2).
  `PhysicsMaterial2D` (62) stores `friction` and `bounciness`.

[Unity 4.6 Sprite ScriptReference](https://docs.unity3d.com/462/Documentation/ScriptReference/Sprite.html)
and [SpriteRenderer ScriptReference](https://docs.unity3d.com/462/Documentation/ScriptReference/SpriteRenderer.html)
define the public contract. **UNVERIFIED:** `settingsRaw` bit assignments and atlas packing rotations,
exact sort distance anchor/ties and interleaving with other renderers, and runtime `Sprite.Create`
tight outline/extrusion (the shim uses a quad). Sprite materials use the unlit sprite path, not arbitrary
ShaderLab passes. 2D colliders and bodies are stored only; no 2D queries, contacts or simulation.

### 9.4 Per-version runtime routing

UFunPlayer (mtdcmz, GPL-3) ships one original
`webplayer_win.dll` per Unity major release in its `Runtime` folder and picks
one from the bundle header's `unityVersion` string (e.g. `3.5.7f6`) before
loading. Web content is **not** forward-compatible across majors, so our player
routes to matching parsers and shim profiles the same way.

Routing key: parse `unityRevision` (the legacy `unityVersion` field is a `N.x.x` placeholder; verified) as `major.minor.patch<type><n>`. If it is
missing or unparsable (some v1/v2 legacy headers), fall back to the
SerializedFile metadata `unityVersion` (format v7+). After that, fall back to
the SerializedFile format version.

| Bundle era | Container | Typical SerializedFile format | Mono profile | Shim profile |
|---|---|---|---|---|
| 2.x (2.0 to 2.6) | `UnityWeb` v1 to v2 | 5 to 7 | .NET 2.0 subset (`mscorlib` 2.0) | `unity2` |
| 3.0 to 3.5 | `UnityWeb`/`UnityRaw` v2 to v3 | 8 to 9 | .NET 2.0/3.5 (`mscorlib` 2.0) | `unity3` |
| 4.0 to 4.7 | `UnityWeb`/`UnityRaw` v3 | 9 to 15 | .NET 2.0/3.5 | `unity4` |
| 5.0 to 5.3 (last web player era) | `UnityWeb` v3 or `UnityFS` v6 | 14 to 17 | .NET 3.5 | `unity5` |

These ranges are `[verify]` against real samples (section 10). What routing
decides:

1. Which container reader to use. This is decided by the signature and the
   version.
2. How the SerializedFile header and type metadata are parsed. This is decided
   by the format version, not the Unity version.
3. Which `UnityEngine` shim API surface is exposed to the game's assemblies.
   API members were added, removed, or changed behavior between majors.
   Examples: `GUITexture`/`GUIText` were deprecated in 5.x, `Application.LoadLevel`
   gained async variants, and `Object` null semantics stayed the same. The
   `uwp api-audit` output per bundle feeds this decision.
4. Quirks that only apply from a given version onward, behind explicit version
   predicates. Do not sniff heuristically.

Unknown or future versions route to the nearest lower known profile and log a
warning.

## 10. Open questions and verification status

**Settled by real samples (2026-12-07; 2.6.1f3, 3.4.1f5, 4.1.2f1, 4.3.4f1):**

- Legacy `UnityWeb` payload is **one** LZMA stream (13-byte alone header) for the whole file. The level table entries are **cumulative** `(compressedEnd, uncompressedEnd)` checkpoints relative to the payload start, and the last entry equals the full stream. Do not sum them. Confirmed on angry-bots (4 levels) and lego (26 levels).
- Legacy v2/v3 directory offsets are absolute in the decompressed stream. The first file starts right after the directory (v3: at `fileInfoHeaderSize`). Entries may be 4-byte aligned.
- `UnityWeb`/`UnityRaw` v6 (UnityFS layout) writes one padding byte after `flags` before BlocksInfo; `UnityFS` does not. Confirmed on the LEGO DC Mighty Micros bundle (5.3.3f1): `flags = 0x143`, LZ4HC BlocksInfo at 48 after a 47-byte header, one LZMA storage block.
- Legacy header `unityVersion` is a placeholder (`2.x.x`/`3.x.x`). Route on `unityRevision` (section 9.4). SerializedFile v6 has no version string.
- SerializedFile < 13: the object record's `typeId` is the **class id** (scripts use negative ids, e.g. -1, -14), not a type-table index. v<9 metadata sits at `fileSize - metadataSize`, with the endian byte first.
- Childless non-primitive TypeTree nodes (empty `GameManager`/`LevelGameManager` roots) occur and must be read as empty structs.

**Still open (need UnityFS / flagged samples):**

1. **v6/v7 alignment rules (section 3.3):** Test all four combinations of version (6, 7) and flag (0x80, 0x200).
2. **BlockInfoNeedPaddingAtStart (section 3.4):** Find a sample with `0x200` set and confirm the padding.
3. **OldWebPluginCompatibility (section 3.5):** Find a sample with `0x100` set and record its layout.
4. **Node flag 0x04 (section 4.3):** Confirm that it marks serialized files across samples.
5. **Directory without 0x40 (section 4.1):** Find a sample with `0x40` clear and document where the directory lives.
6. **Raw blocks with a compressing codec (section 5.4):** Measure how often it happens.

---

## 11. References

Cross-checked against these projects (no code copied):

- **AssetStudio** — C# asset extractor; reference for UnityFS header and BlocksInfo handling.
- **AssetRipper** — Asset extraction/conversion; reference for per-version type databases (section 9).
- **quickbms** (`unity3d_webplayer.bms`) — legacy `UnityWeb` / `UnityRaw` path.
- **UnityPackFF** — Unity package and bundle format notes.
- **OpenFusion** — Format research notes for Unity bundles.

When a reference and a sample bundle disagree, the sample wins. Record disagreements in section 10.
