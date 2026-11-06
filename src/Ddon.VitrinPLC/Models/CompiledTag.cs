namespace Ddon.VitrinPLC.Models;

public sealed class CompiledTag
{
    public TagDefinition Definition { get; }
    public ParsedAddress Address { get; }
    public int ByteSize { get; }

    public CompiledTag(TagDefinition definition, ParsedAddress address, int byteSize)
    {
        Definition = definition;
        Address = address;
        ByteSize = byteSize;
    }

    public string Name => Definition.Name;
    public PlcDataType Type => Definition.Type;
    public int StringLength => Definition.StringLength;
    public string RegionKey => Address.RegionKey;
    public string Area => Address.Area;
    public int StartOffset => Address.ByteOffset;
    public int EndOffset => Address.ByteOffset + ByteSize;
    public int BitIndex => Address.BitIndex;
    public bool IsBit => Address.IsBit;

    public override string ToString() =>
        $"[{Type}] {Name} @ {Address.Original} → {RegionKey}[{StartOffset}..{EndOffset})";

    public static CompiledTag Compile(TagDefinition definition, ParsedAddress address) =>
        new(definition, address, PlcByteSize.Get(definition.Type, definition.StringLength));
}
