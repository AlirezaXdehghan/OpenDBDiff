using OpenDBDiff.Abstractions.Schema;
using OpenDBDiff.Abstractions.Schema.Model;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

namespace OpenDBDiff.SqlServer.Schema.Options
{
    public class SqlOption : IOption
    {
        private const string RootElementName = "SqlOption";
        private const string FormatVersion = "1";

        public SqlOption()
        {
            Defaults = new SqlOptionDefault();
            Ignore = new SqlOptionIgnore(true);
            Script = new SqlOptionScript();
            Filters = new SqlOptionFilter();
            Comparison = new SqlOptionComparison();
        }

        public SqlOption(Boolean defaultFilter)
        {
            Defaults = new SqlOptionDefault();
            Ignore = new SqlOptionIgnore(defaultFilter);
            Script = new SqlOptionScript();
            Filters = new SqlOptionFilter();
            Comparison = new SqlOptionComparison();
        }

        public SqlOption(IOption option)
        {
            Defaults = new SqlOptionDefault(option.Defaults);
            Ignore = new SqlOptionIgnore(option.Ignore);
            Script = new SqlOptionScript(option.Script);
            Filters = new SqlOptionFilter(option.Filters);
            Comparison = new SqlOptionComparison(option.Comparison);
        }

        public SqlOptionComparison Comparison { get; set; }

        public SqlOptionFilter Filters { get; set; }

        /// <summary>
        /// Gets or sets the option filter.
        /// </summary>
        /// <value>The option filter.</value>
        public SqlOptionIgnore Ignore { get; set; }

        /// <summary>
        /// Gets or sets the option default.
        /// </summary>
        /// <value>The option default.</value>
        public SqlOptionDefault Defaults { get; set; }

        public SqlOptionScript Script { get; set; }

        IOptionFilter IOption.Filters { get { return Filters; } }
        IOptionsContainer<string> IOption.Defaults { get { return Defaults; } }
        IOptionsContainer<bool> IOption.Ignore { get { return Ignore; } }

        IOptionsContainer<bool> IOption.Script { get { return Script; } }

        IOptionComparison IOption.Comparison { get { return Comparison; } }

        /// <summary>
        /// Serializes every option section (and the name filter list) to a small XML document,
        /// readable back with <see cref="Deserialize"/>.
        /// </summary>
        public string Serialize()
        {
            var root = new XElement(RootElementName,
                new XAttribute("version", FormatVersion),
                SerializeSection("Defaults", Defaults.GetOptions()),
                SerializeSection("Ignore", ToStrings(Ignore.GetOptions())),
                SerializeSection("Script", ToStrings(Script.GetOptions())),
                SerializeSection("Comparison", Comparison.GetOptions()),
                new XElement("Filters",
                    Filters.Items.Select(item => new XElement("Item",
                        new XAttribute("type", item.ObjectType.ToString()),
                        new XAttribute("pattern", item.FilterPattern ?? string.Empty)))));

            return root.ToString(SaveOptions.DisableFormatting);
        }

        /// <summary>
        /// Restores options written by <see cref="Serialize"/>. Never throws: it starts from the defaults
        /// and overlays only the stored values it recognises, so settings written by an older version
        /// (missing keys) or a newer one (unknown keys) still load, and unreadable values keep their default.
        /// </summary>
        public static SqlOption Deserialize(string serialized)
        {
            var option = new SqlOption();
            if (string.IsNullOrWhiteSpace(serialized))
                return option;

            XElement root;
            try
            {
                root = XElement.Parse(serialized);
            }
            catch (Exception)
            {
                return option;
            }

            if (root.Name.LocalName != RootElementName)
                return option;

            ApplySection(root.Element("Defaults"), option.Defaults, option.Defaults.GetOptions().Keys);
            ApplySection(root.Element("Ignore"), option.Ignore, option.Ignore.GetOptions().Keys);
            ApplySection(root.Element("Script"), option.Script, option.Script.GetOptions().Keys);
            ApplySection(root.Element("Comparison"), option.Comparison, option.Comparison.GetOptions().Keys);
            ApplyFilters(root.Element("Filters"), option.Filters);

            return option;
        }

        private static XElement SerializeSection(string name, IDictionary<string, string> values)
        {
            return new XElement(name,
                values.Select(pair => new XElement("Option",
                    new XAttribute("name", pair.Key),
                    new XAttribute("value", pair.Value ?? string.Empty))));
        }

        private static IDictionary<string, string> ToStrings(IDictionary<string, bool> values)
        {
            return values.ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
        }

        private static void ApplySection(XElement section, object target, ICollection<string> knownKeys)
        {
            if (section == null)
                return;

            foreach (var element in section.Elements("Option"))
            {
                try
                {
                    var name = (string)element.Attribute("name");
                    var value = (string)element.Attribute("value");
                    // Only keys the current version exposes through GetOptions() are restored.
                    if (name == null || value == null || !knownKeys.Contains(name))
                        continue;

                    var property = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (property == null || !property.CanWrite)
                        continue;

                    object converted;
                    if (TryConvert(value, property.PropertyType, out converted))
                        property.SetValue(target, converted, null);
                }
                catch (Exception)
                {
                    // An unreadable entry keeps its default value.
                }
            }
        }

        private static bool TryConvert(string value, Type type, out object converted)
        {
            converted = null;
            if (type == typeof(string))
            {
                converted = value;
                return true;
            }

            if (type == typeof(bool))
            {
                bool parsed;
                if (!bool.TryParse(value, out parsed))
                    return false;
                converted = parsed;
                return true;
            }

            if (type.IsEnum)
            {
                try
                {
                    var parsed = Enum.Parse(type, value, true);
                    if (!Enum.IsDefined(type, parsed))
                        return false;
                    converted = parsed;
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            return false;
        }

        private static void ApplyFilters(XElement section, SqlOptionFilter filters)
        {
            // No stored list (older settings): keep the default filters.
            if (section == null)
                return;

            var items = new List<SqlOptionFilterItem>();
            foreach (var element in section.Elements("Item"))
            {
                try
                {
                    var type = (string)element.Attribute("type");
                    var pattern = (string)element.Attribute("pattern");
                    if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(pattern))
                        continue;

                    var objectType = (ObjectType)Enum.Parse(typeof(ObjectType), type, true);
                    if (!Enum.IsDefined(typeof(ObjectType), objectType))
                        continue;

                    // SqlOptionFilter.GetOptions() keys the list by pattern, so a repeated pattern would make
                    // the copy constructor (used by the Options dialog) throw.
                    if (items.Any(i => i.FilterPattern == pattern))
                        continue;

                    items.Add(new SqlOptionFilterItem(objectType, pattern));
                }
                catch (Exception)
                {
                    // An unreadable filter entry is skipped.
                }
            }

            filters.Items.Clear();
            foreach (var item in items)
                filters.Items.Add(item);
        }
    }
}
