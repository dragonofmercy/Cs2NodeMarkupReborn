using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace IMT.Markings
{
    /// <summary>
    /// One marking of an intersection, stored on the node entity (saved with the city, dies with the node).
    /// A point is (edge entity, index of the lane border across that edge end), see MarkingGeometry.GetPoints.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingLine : IBufferElementData, ISerializable
    {
        // 2: m_Offset and m_LineWidth (crosswalk styles). 3: m_Invert. 4: m_OffsetAfter. 5: m_ShiftA and m_ShiftB (sideways shift of each end).
        // 6: m_CutA and m_CutB (length left undrawn at each end). 7: m_LineWidth is a double line's spacing too.
        private const byte kVersion = 7;

        public Entity m_EdgeA;
        public Entity m_EdgeB;
        public byte m_IndexA;
        public byte m_IndexB;
        public LineStyle m_Style;
        public Color32 m_Color;
        public float m_Width;
        public float m_Dash;
        public float m_Gap;
        public float m_Offset;
        public float m_LineWidth;
        public bool m_Invert;
        public float m_OffsetAfter;
        // Placement, not look: the sideways shift of each end from its road point, in metres.
        public float m_ShiftA;
        public float m_ShiftB;
        // Placement too: the length left undrawn from each end, in metres. The line keeps its curve and its points.
        public float m_CutA;
        public float m_CutB;

        /// <summary>The placement of both ends: shifts (x: A, y: B), then cuts (z: A, w: B).</summary>
        public float4 Offsets
        {
            get => new float4(m_ShiftA, m_ShiftB, m_CutA, m_CutB);
            set
            {
                m_ShiftA = value.x;
                m_ShiftB = value.y;
                m_CutA = value.z;
                m_CutB = value.w;
            }
        }

        public LineLook Look => new LineLook { Style = m_Style, Color = m_Color, Width = m_Width, Dash = m_Dash, Gap = m_Gap, Hidden = false, Offset = m_Offset, LineWidth = m_LineWidth, Invert = m_Invert, OffsetAfter = m_OffsetAfter };

        /// <summary>Takes every field of a look but Hidden and the cuts (a whole line is never hidden, its segments are, and it has its own cuts).</summary>
        public void SetLook(LineLook look)
        {
            m_Style = look.Style;
            m_Color = look.Color;
            m_Width = look.Width;
            m_Dash = look.Dash;
            m_Gap = look.Gap;
            m_Offset = look.Offset;
            m_LineWidth = look.LineWidth;
            m_Invert = look.Invert;
            m_OffsetAfter = look.OffsetAfter;
        }

        /// <summary>A crosswalk style joins two points of one road end; between two roads it is drawn as a line.</summary>
        public bool IsCrosswalk => MarkingStrokes.IsCrosswalk(m_Style) && IsAcrossEnd;
        /// <summary>Both points on one road end (or one row of a roundabout's ring): a straight line across it.</summary>
        public bool IsAcrossEnd => MarkingPoints.SameEnd(m_EdgeA, m_IndexA, m_EdgeB, m_IndexB);

        public bool IsFrom(Entity edgeA, int indexA, Entity edgeB, int indexB) => m_EdgeA == edgeA && m_IndexA == indexA && m_EdgeB == edgeB && m_IndexB == indexB;

        public bool Connects(Entity edgeA, int indexA, Entity edgeB, int indexB) => IsFrom(edgeA, indexA, edgeB, indexB) || IsFrom(edgeB, indexB, edgeA, indexA);

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(m_EdgeA);
            writer.Write(m_EdgeB);
            writer.Write(m_IndexA);
            writer.Write(m_IndexB);
            writer.Write((byte)m_Style);
            writer.Write(m_Color);
            writer.Write(m_Width);
            writer.Write(m_Dash);
            writer.Write(m_Gap);
            writer.Write(m_Offset);
            writer.Write(m_LineWidth);
            writer.Write(m_Invert);
            writer.Write(m_OffsetAfter);
            writer.Write(m_ShiftA);
            writer.Write(m_ShiftB);
            writer.Write(m_CutA);
            writer.Write(m_CutB);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out byte version);
            // Unknown bytes cannot be skipped, so a newer version is still read as this one.
            if (version > kVersion) Mod.log.Warn($"MarkingLine: unexpected save version {version}, reading it as version {kVersion}.");
            reader.Read(out m_EdgeA);
            reader.Read(out m_EdgeB);
            reader.Read(out m_IndexA);
            reader.Read(out m_IndexB);
            reader.Read(out byte style);
            m_Style = (LineStyle)style;
            reader.Read(out m_Color);
            reader.Read(out m_Width);
            reader.Read(out m_Dash);
            reader.Read(out m_Gap);
            if (version >= 2)
            {
                reader.Read(out m_Offset);
                reader.Read(out m_LineWidth);
            }
            else
            {
                m_Offset = MarkingStrokes.DefaultCrosswalk.Offset;
                m_LineWidth = MarkingStrokes.DefaultCrosswalk.LineWidth;
            }
            if (version >= 3) reader.Read(out m_Invert);
            if (version >= 4) reader.Read(out m_OffsetAfter);
            else m_OffsetAfter = MarkingStrokes.DefaultCrosswalk.OffsetAfter;
            if (version >= 5)
            {
                reader.Read(out m_ShiftA);
                reader.Read(out m_ShiftB);
            }
            else m_ShiftA = m_ShiftB = 0f;
            if (version >= 6)
            {
                reader.Read(out m_CutA);
                reader.Read(out m_CutB);
            }
            else m_CutA = m_CutB = 0f;
            // Double lines used to be one width apart: they keep that look.
            if (version < 7 && MarkingStrokes.IsDouble(m_Style)) m_LineWidth = m_Width;
        }
    }
}
