using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class CatalogDocument
    {
        private static readonly Regex Token = new(
            @"\G[ \r\n\t]*(?:""(?:[^""\\\x00-\x1f]|\\(?:[""\\/bfnrt]|u[0-9a-fA-F]{4}))*""|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?|true|false|null|[{}\[\]:,])",
            RegexOptions.CultureInvariant);
        private static readonly char[] Whitespace = { ' ', '\r', '\n', '\t' };

        private readonly string name, json;
        private int offset;
        private string current;
        private object parsedRoot;

        internal CatalogDocument(string name, string json)
        {
            this.name = name;
            this.json = json ?? throw Error(name, "$", "$", "required TextAsset missing");
        }

        internal static InvalidOperationException Error(string catalog, string record, string field, string reason) =>
            new($"{catalog} [{record}] {field}: {reason}");

        internal static DefinitionId Id(string catalog, string record, string field, string value)
        {
            try { return new DefinitionId(value); }
            catch (ArgumentException) { throw Error(catalog, record, field, "invalid stable ID"); }
        }

        internal T Read<T>(params string[] optionalFields)
        {
            Advance();
            object root = ReadValue("$", "$", 0);
            if (current != null)
                throw Error(name, "$", "$", $"unexpected trailing JSON at offset {offset}");
            Check(root, typeof(T), "$", "$", new HashSet<string>(optionalFields, StringComparer.Ordinal));
            parsedRoot = root;
            return JsonUtility.FromJson<T>(json);
        }

        internal bool HasArrayField(string array, int index, string field) =>
            ((Dictionary<string, object>)((List<object>)((Dictionary<string, object>)parsedRoot)[array])[index])
                .ContainsKey(field);

        private void Advance()
        {
            var match = Token.Match(json, offset);
            if (match.Success)
            {
                offset += match.Length;
                current = match.Value.TrimStart(Whitespace);
                return;
            }
            current = json.Substring(offset).Trim(Whitespace).Length == 0 ? null : "\0";
        }

        private void Expect(string token, string record, string field)
        {
            if (current != token)
                throw Error(name, record, field, $"expected '{token}' near offset {offset}");
            Advance();
        }

        private object ReadValue(string record, string path, int depth)
        {
            if (current == "\0")
                throw Error(name, record, path, $"invalid JSON token at offset {offset}");
            if (depth > 64 || current is null or "}" or "]" or "," or ":")
                throw Error(name, record, path, $"invalid JSON value near offset {offset}");
            if (current == "{")
            {
                var fields = new Dictionary<string, object>(StringComparer.Ordinal);
                Advance();
                if (current != "}")
                {
                    do
                    {
                        if (fields.Count > 0)
                            Advance();
                        if (current == null || current[0] != '"')
                            throw Error(name, record, path, $"expected JSON property near offset {offset}");
                        string field = Decode(current);
                        Advance();
                        string property = $"{path}.{field}";
                        string entry = Record(fields, record);
                        Expect(":", entry, property);
                        if (!fields.TryAdd(field, ReadValue(entry, property, depth + 1)))
                            throw Error(name, Record(fields, record), $"{path}.{field}", "duplicate JSON property");
                    }
                    while (current == ",");
                }
                Expect("}", Record(fields, record), path);
                return fields;
            }
            if (current == "[")
            {
                var values = new List<object>();
                Advance();
                if (current != "]")
                {
                    values.Add(ReadValue(record, $"{path}[0]", depth + 1));
                    while (current == ",")
                    {
                        Advance();
                        values.Add(ReadValue(record, $"{path}[{values.Count}]", depth + 1));
                    }
                }
                Expect("]", record, path);
                return values;
            }
            string token = current;
            Advance();
            return token[0] == '"' ? Decode(token) : token switch
            {
                "true" => true,
                "false" => false,
                "null" => null,
                _ => new Number(token)
            };
        }

        private readonly struct Number
        {
            internal readonly string Text;
            internal Number(string text) => Text = text;
        }

        private static string Decode(string token) => Regex.Replace(token.Substring(1, token.Length - 2),
            @"\\(?:u[0-9a-fA-F]{4}|.)", match => match.Value[1] switch
            {
                'u' => ((char)int.Parse(match.Value.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString(),
                'b' => "\b", 'f' => "\f", 'n' => "\n", 'r' => "\r", 't' => "\t",
                _ => match.Value.Substring(1)
            });

        private static string Record(Dictionary<string, object> fields, string fallback)
        {
            foreach (string key in new[] { "id", "presetId", "hullId", "hull" })
                if (fields.TryGetValue(key, out var value) && value is string id)
                    return id;
            return fallback;
        }

        private static bool HasSignificantDigit(string number)
        {
            foreach (char character in number)
            {
                if (character is 'e' or 'E')
                    break;
                if (character is >= '1' and <= '9')
                    return true;
            }
            return false;
        }

        private void Check(object value, Type type, string record, string field, HashSet<string> optionalFields)
        {
            if (type.IsArray && value is List<object> array)
            {
                for (int i = 0; i < array.Count; i++)
                    Check(array[i], type.GetElementType(), record, $"{field}[{i}]", optionalFields);
                return;
            }
            if (type == typeof(string) && value is string || type == typeof(bool) && value is bool)
                return;
            if (value is Number number)
            {
                if (type == typeof(int) && int.TryParse(number.Text, NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture, out _))
                    return;
                if ((type == typeof(float) || type == typeof(double)) &&
                    double.TryParse(number.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                    double.IsFinite(parsed) && (parsed != 0 || !HasSignificantDigit(number.Text)) &&
                    (type == typeof(double) || float.IsFinite((float)parsed) && (parsed == 0 || (float)parsed != 0)))
                    return;
                throw Error(name, record, field, "number is outside the supported representation or has the wrong type");
            }
            if (!type.IsArray && type.IsClass && type != typeof(string) && value is Dictionary<string, object> fields)
            {
                record = Record(fields, record);
                foreach (var member in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
                {
                    string path = $"{field}.{member.Name}";
                    if (fields.TryGetValue(member.Name, out var item))
                        Check(item, member.FieldType, record, path, optionalFields);
                    else if (!optionalFields.Contains(member.Name))
                        throw Error(name, record, path, "required field missing");
                }
                foreach (string key in fields.Keys)
                    if (type.GetField(key, BindingFlags.Instance | BindingFlags.Public) == null)
                        throw Error(name, record, $"{field}.{key}", "unknown field");
                return;
            }
            throw Error(name, record, field, $"expected {type.Name}");
        }
    }
}
