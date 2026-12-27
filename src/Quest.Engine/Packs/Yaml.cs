using Quest.Engine.Core;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Quest.Engine.Packs;

/// <summary>YAML reading for pack files: hyphenated keys, namespaced ids and forgiving enums.</summary>
internal static class Yaml
{
    private static readonly IDeserializer Untyped = new DeserializerBuilder().Build();

    private static readonly ISerializer Writer = new SerializerBuilder().Build();

    /// <summary>Parses YAML into plain dictionaries, lists and strings.</summary>
    public static object? ReadUntyped(string text) => Untyped.Deserialize<object?>(text);

    /// <summary>
    /// Turns a plain YAML value into a typed definition. Bare ids are put in
    /// <paramref name="defaultNamespace"/>.
    /// </summary>
    public static T Convert<T>(object data, string defaultNamespace) => Read<T>(Writer.Serialize(data), defaultNamespace);

    public static T Read<T>(string text, string defaultNamespace) =>
        new DeserializerBuilder()
            .WithNamingConvention(HyphenatedNamingConvention.Instance)
            .WithTypeConverter(new IdConverter(defaultNamespace))
            .WithTypeConverter(new PackVersionConverter())
            .WithTypeConverter(new VersionRequirementConverter())
            .WithTypeConverter(new EnumConverter())
            .WithNodeTypeResolver(new ReadOnlyCollectionResolver())
            .WithEnforceRequiredMembers()
            .Build()
            .Deserialize<T>(text);

    /// <summary>Lets definitions expose read-only collections by building the mutable ones behind them.</summary>
    private sealed class ReadOnlyCollectionResolver : INodeTypeResolver
    {
        public bool Resolve(NodeEvent? nodeEvent, ref Type currentType)
        {
            if (!currentType.IsGenericType)
            {
                return false;
            }

            var definition = currentType.GetGenericTypeDefinition();
            var arguments = currentType.GetGenericArguments();
            if (definition == typeof(IReadOnlyList<>) || definition == typeof(IReadOnlyCollection<>) || definition == typeof(IEnumerable<>))
            {
                currentType = typeof(List<>).MakeGenericType(arguments);
                return true;
            }

            if (definition == typeof(IReadOnlyDictionary<,>))
            {
                currentType = typeof(Dictionary<,>).MakeGenericType(arguments);
                return true;
            }

            return false;
        }
    }

    private abstract class ScalarConverter : IYamlTypeConverter
    {
        public abstract bool Accepts(Type type);

        public object? ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
        {
            var scalar = parser.Consume<Scalar>();
            try
            {
                return Parse(scalar.Value, type);
            }
            catch (FormatException ex)
            {
                throw new YamlException(scalar.Start, scalar.End, ex.Message, ex);
            }
        }

        public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer) =>
            emitter.Emit(new Scalar(value?.ToString() ?? string.Empty));

        protected abstract object Parse(string text, Type type);
    }

    private sealed class IdConverter(string defaultNamespace) : ScalarConverter
    {
        public override bool Accepts(Type type) => type == typeof(Id);

        protected override object Parse(string text, Type type) =>
            string.IsNullOrWhiteSpace(text) ? default(Id) : Id.Qualify(text.Trim(), defaultNamespace);
    }

    private sealed class PackVersionConverter : ScalarConverter
    {
        public override bool Accepts(Type type) => type == typeof(PackVersion);

        protected override object Parse(string text, Type type) => PackVersion.Parse(text);
    }

    private sealed class VersionRequirementConverter : ScalarConverter
    {
        public override bool Accepts(Type type) => type == typeof(VersionRequirement);

        protected override object Parse(string text, Type type) => new VersionRequirement(text);
    }

    /// <summary>Accepts <c>physical</c>, <c>Physical</c> or <c>light-source</c> style enum names.</summary>
    private sealed class EnumConverter : ScalarConverter
    {
        public override bool Accepts(Type type) => type.IsEnum;

        protected override object Parse(string text, Type type) =>
            Enum.TryParse(type, text.Replace("-", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var value)
                ? value
                : throw new FormatException($"'{text}' is not one of: {string.Join(", ", Enum.GetNames(type)).ToLowerInvariant()}.");
    }
}
