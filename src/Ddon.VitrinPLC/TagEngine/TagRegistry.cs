using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Ddon.VitrinPLC.Abstractions;
using Ddon.VitrinPLC.Models;

namespace Ddon.VitrinPLC.TagEngine
{
    public sealed class TagRegistry : ITagRegistry
    {
        private readonly IPlcAddressParser _parser;
        private readonly ConcurrentDictionary<string, CompiledTag> _tags = new(StringComparer.OrdinalIgnoreCase);

        public TagRegistry(IPlcAddressParser parser)
        {
            _parser = parser ?? throw new ArgumentNullException(nameof(parser));
        }

        public event EventHandler<TagDefinition> TagRegistered;
        public event EventHandler<string> TagUnregistered;

        public void Register(TagDefinition tag)
        {
            ArgumentNullException.ThrowIfNull(tag);
            var compiled = Compile(tag);
            if (!_tags.TryAdd(tag.Name, compiled))
                throw new InvalidOperationException($"Tag '{tag.Name}' 已注册，请检查是否重复定义。");
            TagRegistered?.Invoke(this, tag);
        }

        public bool Unregister(string tagName)
        {
            if (!_tags.TryRemove(tagName, out _))
                return false;
            TagUnregistered?.Invoke(this, tagName);
            return true;
        }

        public TagDefinition Resolve(string tagName) => ResolveCompiled(tagName).Definition;

        public CompiledTag ResolveCompiled(string tagName)
        {
            if (_tags.TryGetValue(tagName, out var compiled)) return compiled;
            throw new KeyNotFoundException($"Tag '{tagName}' 未注册。请先调用 MapTag() 或 Register()。");
        }

        public IReadOnlyList<TagDefinition> GetAll() =>
            _tags.Values.Select(x => x.Definition).ToList().AsReadOnly();

        public IReadOnlyList<CompiledTag> GetCompiled() => _tags.Values.ToList().AsReadOnly();

        private CompiledTag Compile(TagDefinition tag) =>
            CompiledTag.Compile(tag, _parser.Parse(tag.Address, tag.Type));
    }
}
