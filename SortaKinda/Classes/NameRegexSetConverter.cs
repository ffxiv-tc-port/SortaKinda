using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using KamiLib.Classes;

namespace SortaKinda.Classes;

/// <summary>
/// 讀 <see cref="SortingRule.AllowedNameRegexes"/>：同一段文字在整個插件生命週期共用同一個已建好的 Regex。
/// 規則檔每次登入都整份重讀，而 UserRegex 每讀一條就建一次 NonBacktracking Regex（每條約 0.2 MB 暫存）。
/// </summary>
/// <remarks>
/// 結果與預設反序列化相同：Regex 由同一個 UserRegex(string) 建構子建出、不可變且可跨執行緒比對，
/// Regex.ToString() 就是原文字。只有 <c>{"Text": 字串}</c> 這一種形狀走快取，其餘照舊交給預設反序列化。
/// 預設做法每條都是不同的 Regex 物件，同一檔內重複的文字不會被 HashSet 合併；快取物件會相等，所以重複時改建新的。
/// 寫出不經過這裡（同一份 options 的預設序列化，輸出位元組不變）。
/// </remarks>
public sealed class NameRegexSetConverter : JsonConverter<HashSet<UserRegex>> {
    private static readonly ConcurrentDictionary<string, Regex> Built = new(StringComparer.Ordinal);

    public override HashSet<UserRegex>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind is not JsonValueKind.Array) return root.Deserialize<HashSet<UserRegex>>(options);

        var set = new HashSet<UserRegex>();
        foreach (var element in root.EnumerateArray()) {
            if (TryGetText(element) is not { } text) {
                set.Add(element.Deserialize<UserRegex>(options));
                continue;
            }

            if (!set.Add(FromText(text))) set.Add(new UserRegex(text));
        }

        return set;
    }

    public override void Write(Utf8JsonWriter writer, HashSet<UserRegex> value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, options);

    private static UserRegex FromText(string text) {
        if (Built.TryGetValue(text, out var regex)) return new UserRegex(regex);

        var built = new UserRegex(text);
        if (built.Regex is not null) Built.TryAdd(text, built.Regex);
        return built;
    }

    // 預設反序列化屬性名區分大小寫；不是剛好一個 "Text" 字串屬性就回 null（交給預設路徑）。
    private static string? TryGetText(JsonElement element) {
        if (element.ValueKind is not JsonValueKind.Object) return null;

        string? text = null;
        var count = 0;
        foreach (var property in element.EnumerateObject()) {
            if (++count > 1 || property.Name != "Text" || property.Value.ValueKind is not JsonValueKind.String) return null;
            text = property.Value.GetString();
        }

        return text;
    }
}
