using Colossal.Serialization.Entities;
using Unity.Entities;
using UnityEngine;

namespace IMT.Markings
{
    /// <summary>
    /// A saved look over [m_From, m_To] of one line (A to B order), stored on the node entity next to the MarkingLine buffer.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingSegment : IBufferElementData, ISerializable
    {
        // 2: m_Invert. 3: m_CutA and m_CutB (length left undrawn at each end). 4: m_LineWidth (a double line's spacing).
        private const byte kVersion = 4;

        public Entity m_EdgeA;
        public Entity m_EdgeB;
        public byte m_IndexA;
        public byte m_IndexB;
        public float m_From;
        public float m_To;
        public LineStyle m_Style;
        public Color32 m_Color;
        public float m_Width;
        public float m_Dash;
        public float m_Gap;
        public bool m_Hidden;
        public bool m_Invert;
        // As on MarkingLine, from the segment's own ends.
        public float m_CutA;
        public float m_CutB;
        public float m_LineWidth;

        public bool IsOn(MarkingLine line) => line.IsFrom(m_EdgeA, m_IndexA, m_EdgeB, m_IndexB);

        public LookRange Range => new LookRange
        {
            From = m_From,
            To = m_To,
            Look = new LineLook { Style = m_Style, Color = m_Color, Width = m_Width, Dash = m_Dash, Gap = m_Gap, Hidden = m_Hidden, Invert = m_Invert, CutA = m_CutA, CutB = m_CutB, LineWidth = m_LineWidth },
        };

        public static MarkingSegment Create(MarkingLine line, LookRange range)
        {
            return new MarkingSegment
            {
                m_EdgeA = line.m_EdgeA,
                m_EdgeB = line.m_EdgeB,
                m_IndexA = line.m_IndexA,
                m_IndexB = line.m_IndexB,
                m_From = range.From,
                m_To = range.To,
                m_Style = range.Look.Style,
                m_Color = range.Look.Color,
                m_Width = range.Look.Width,
                m_Dash = range.Look.Dash,
                m_Gap = range.Look.Gap,
                m_Hidden = range.Look.Hidden,
                m_Invert = range.Look.Invert,
                m_CutA = range.Look.CutA,
                m_CutB = range.Look.CutB,
                m_LineWidth = range.Look.LineWidth,
            };
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(m_EdgeA);
            writer.Write(m_EdgeB);
            writer.Write(m_IndexA);
            writer.Write(m_IndexB);
            writer.Write(m_From);
            writer.Write(m_To);
            writer.Write((byte)m_Style);
            writer.Write(m_Color);
            writer.Write(m_Width);
            writer.Write(m_Dash);
            writer.Write(m_Gap);
            writer.Write(m_Hidden);
            writer.Write(m_Invert);
            writer.Write(m_CutA);
            writer.Write(m_CutB);
            writer.Write(m_LineWidth);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out byte version);
            // Unknown bytes cannot be skipped, so a newer version is still read as this one.
            if (version > kVersion) Mod.log.Warn($"MarkingSegment: unexpected save version {version}, reading it as version {kVersion}.");
            reader.Read(out m_EdgeA);
            reader.Read(out m_EdgeB);
            reader.Read(out m_IndexA);
            reader.Read(out m_IndexB);
            reader.Read(out m_From);
            reader.Read(out m_To);
            reader.Read(out byte style);
            m_Style = (LineStyle)style;
            reader.Read(out m_Color);
            reader.Read(out m_Width);
            reader.Read(out m_Dash);
            reader.Read(out m_Gap);
            reader.Read(out m_Hidden);
            if (version >= 2) reader.Read(out m_Invert);
            if (version >= 3)
            {
                reader.Read(out m_CutA);
                reader.Read(out m_CutB);
            }
            else m_CutA = m_CutB = 0f;
            if (version >= 4) reader.Read(out m_LineWidth);
            // Double lines used to be one width apart: they keep that look.
            else m_LineWidth = MarkingStrokes.IsDouble(m_Style) ? m_Width : MarkingStrokes.kDoubleSpacing;
        }
    }
}
