using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xrm.Sdk;

namespace CrmAgents.Core.Crm
{
    /// <summary>CRM nesnelerini ajanlara dönecek sade JSON'a çeviren yardımcılar.</summary>
    public static class CrmFormat
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            // Türkçe karakterler \uXXXX olarak kaçışlanmasın
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static string ToJson(object value) => JsonSerializer.Serialize(value, JsonOptions);

        public static string Label(Label label)
        {
            if (label == null) return null;
            return label.UserLocalizedLabel?.Label
                   ?? label.LocalizedLabels?.FirstOrDefault()?.Label;
        }

        /// <summary>FetchXML'e kullanıcı girdisi gömerken XML kaçışı.</summary>
        public static string Xml(string value) => SecurityElement.Escape(value ?? string.Empty);

        public static List<Dictionary<string, object>> Rows(EntityCollection collection)
        {
            return collection.Entities.Select(e =>
            {
                var row = new Dictionary<string, object> { ["_id"] = e.Id };
                foreach (var attribute in e.Attributes)
                {
                    e.FormattedValues.TryGetValue(attribute.Key, out var formatted);
                    row[attribute.Key] = Value(attribute.Value, formatted);
                }
                return row;
            }).ToList();
        }

        public static object Value(object value, string formatted = null)
        {
            switch (value)
            {
                case null:
                    return null;
                case AliasedValue aliased:
                    return Value(aliased.Value, formatted);
                case EntityReference reference:
                    return new { id = reference.Id, entity = reference.LogicalName, name = reference.Name };
                case OptionSetValue option:
                    return formatted != null ? (object)new { value = option.Value, label = formatted } : option.Value;
                case OptionSetValueCollection options:
                    return new { values = options.Select(o => o.Value).ToArray(), label = formatted };
                case Money money:
                    return money.Value;
                case DateTime date:
                    return date.ToString("o", CultureInfo.InvariantCulture);
                case bool b:
                    return formatted != null ? (object)new { value = b, label = formatted } : b;
                case Guid g:
                    return g;
                case string s:
                    return s.Length > 2000 ? s.Substring(0, 2000) + "…" : s;
                case byte[] bytes:
                    return "[ikili veri, " + bytes.Length + " bayt]";
                case int _:
                case long _:
                case decimal _:
                case double _:
                case float _:
                    // float da sayı olarak döner; aksi halde ToString() kültüre göre "1,5" üretiyordu.
                    return value;
                default:
                    return formatted ?? value.ToString();
            }
        }
    }
}
