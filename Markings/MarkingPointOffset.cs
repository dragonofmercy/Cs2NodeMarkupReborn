using Colossal.Serialization.Entities;
using Unity.Entities;

namespace IMT.Markings
{
    /// <summary>
    /// A dragged point: m_Offset metres along its road end from where the lane border puts it, towards the road's right side, and
    /// m_Back metres along its lane line, back into the road or, negative, out into the intersection (the game ends its lines square
    /// to the road, behind or past a skewed road end).
    /// Stored on the node entity next to the MarkingLine buffer.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingPointOffset : IBufferElementData, ISerializable
    {
        private const byte kVersion = 2;

        public Entity m_Edge;
        public byte m_Index;
        public float m_Offset;
        public float m_Back;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(m_Edge);
            writer.Write(m_Index);
            writer.Write(m_Offset);
            writer.Write(m_Back);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out byte version);
            if (version > kVersion) Mod.log.Warn($"MarkingPointOffset: unexpected save version {version}, reading it as version {kVersion}.");
            reader.Read(out m_Edge);
            reader.Read(out m_Index);
            reader.Read(out m_Offset);
            // Version 1 had no m_Back.
            if (version >= 2) reader.Read(out m_Back);
        }
    }
}
