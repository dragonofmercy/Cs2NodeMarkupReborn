using Colossal.Serialization.Entities;
using Unity.Entities;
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
        private const byte kVersion = 1;

        public Entity m_EdgeA;
        public Entity m_EdgeB;
        public byte m_IndexA;
        public byte m_IndexB;
        public LineStyle m_Style;
        public Color32 m_Color;
        public float m_Width;
        public float m_Dash;
        public float m_Gap;

        public LineLook Look => new LineLook { Style = m_Style, Color = m_Color, Width = m_Width, Dash = m_Dash, Gap = m_Gap, Hidden = false };

        public bool Connects(Entity edgeA, int indexA, Entity edgeB, int indexB)
        {
            return (m_EdgeA == edgeA && m_IndexA == indexA && m_EdgeB == edgeB && m_IndexB == indexB)
                || (m_EdgeA == edgeB && m_IndexA == indexB && m_EdgeB == edgeA && m_IndexB == indexA);
        }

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
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out byte _);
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
        }
    }
}
