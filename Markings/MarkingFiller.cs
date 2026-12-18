using Colossal.Serialization.Entities;
using Unity.Entities;
using UnityEngine;

namespace IMT.Markings
{
    /// <summary>A painted area of an intersection, stored on the node entity. Its corners are the next run of the MarkingFillerVertex buffer.</summary>
    [InternalBufferCapacity(0)]
    public struct MarkingFiller : IBufferElementData, ISerializable
    {
        // 2: m_BaseSide.
        private const byte kVersion = 2;

        public LineStyle m_Style;
        public Color32 m_Color;
        public float m_Width;
        public float m_Gap;
        public float m_Offset;
        public float m_Angle;
        public bool m_Invert;
        public int m_VertexCount;
        /// <summary>The side the pattern is measured from, counted from 1 in corner order; 0 lets the contour pick it.</summary>
        public int m_BaseSide;

        public LineLook Look => new LineLook { Style = m_Style, Color = m_Color, Width = m_Width, Gap = m_Gap, Offset = m_Offset, Angle = m_Angle, Invert = m_Invert };

        /// <summary>Takes every field of a look that fillers have.</summary>
        public void SetLook(LineLook look)
        {
            m_Style = look.Style;
            m_Color = look.Color;
            m_Width = look.Width;
            m_Gap = look.Gap;
            m_Offset = look.Offset;
            m_Angle = look.Angle;
            m_Invert = look.Invert;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write((byte)m_Style);
            writer.Write(m_Color);
            writer.Write(m_Width);
            writer.Write(m_Gap);
            writer.Write(m_Offset);
            writer.Write(m_Angle);
            writer.Write(m_Invert);
            writer.Write(m_VertexCount);
            writer.Write(m_BaseSide);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out byte version);
            // Unknown bytes cannot be skipped, so a newer version is still read as this one.
            if (version > kVersion) Mod.log.Warn($"MarkingFiller: unexpected save version {version}, reading it as version {kVersion}.");
            reader.Read(out byte style);
            m_Style = (LineStyle)style;
            reader.Read(out m_Color);
            reader.Read(out m_Width);
            reader.Read(out m_Gap);
            reader.Read(out m_Offset);
            reader.Read(out m_Angle);
            reader.Read(out m_Invert);
            reader.Read(out m_VertexCount);
            if (version >= 2) reader.Read(out m_BaseSide);
            else m_BaseSide = 0;
        }
    }

    /// <summary>
    /// A corner of a filler. The buffer holds the corners of all fillers of the node, one run per filler in filler order.
    /// A road point is (m_EdgeA, m_IndexA), the other edges are Null. A crossing is two lines, A to B and C to D.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingFillerVertex : IBufferElementData, ISerializable
    {
        private const byte kVersion = 1;

        public Entity m_EdgeA;
        public Entity m_EdgeB;
        public Entity m_EdgeC;
        public Entity m_EdgeD;
        public byte m_IndexA;
        public byte m_IndexB;
        public byte m_IndexC;
        public byte m_IndexD;
        /// <summary>The place of a crossing on its first line: two lines may cross twice. -1 for a road point.</summary>
        public float m_T;

        /// <summary>By m_T, not by the edges: those of removed roads may read back as Null.</summary>
        public bool IsCrossing => m_T >= 0f;

        public bool IsCrossingOf(MarkingLine line) => IsCrossing && (IsFirst(line) || IsSecond(line));

        public bool IsFirst(MarkingLine line) => line.IsFrom(m_EdgeA, m_IndexA, m_EdgeB, m_IndexB);

        public bool IsSecond(MarkingLine line) => line.IsFrom(m_EdgeC, m_IndexC, m_EdgeD, m_IndexD);

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(m_EdgeA);
            writer.Write(m_EdgeB);
            writer.Write(m_EdgeC);
            writer.Write(m_EdgeD);
            writer.Write(m_IndexA);
            writer.Write(m_IndexB);
            writer.Write(m_IndexC);
            writer.Write(m_IndexD);
            writer.Write(m_T);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out byte version);
            if (version != kVersion) Mod.log.Warn($"MarkingFillerVertex: unexpected save version {version}, reading it as version {kVersion}.");
            reader.Read(out m_EdgeA);
            reader.Read(out m_EdgeB);
            reader.Read(out m_EdgeC);
            reader.Read(out m_EdgeD);
            reader.Read(out m_IndexA);
            reader.Read(out m_IndexB);
            reader.Read(out m_IndexC);
            reader.Read(out m_IndexD);
            reader.Read(out m_T);
        }
    }
}
