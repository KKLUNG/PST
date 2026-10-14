using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;

namespace BaseComponents
{
    /// <summary>BaseGridColumn 的設定與內容</summary>
    public sealed record BaseGridColumnInfo(string Key, string? Width, bool Movable, RenderFragment? Content = null);

    /// <summary>使用者調整後的清單狀態 (存在瀏覽器 localStorage)</summary>
    public sealed class BaseGridState
    {
        /// <summary>欄位順序 (Key)</summary>
        public List<string> Order { get; set; } = new();

        /// <summary>使用者調整過的欄寬 (px)</summary>
        public Dictionary<string, double> Widths { get; set; } = new();
    }

    /// <summary>
    /// 清單欄位順序與欄寬的規則
    /// </summary>
    public static class BaseGridRules
    {
        /// <summary>
        /// 讀取欄位定義中的 BaseGridColumn (Key、寬度、可否移動、內容)，依宣告順序；
        /// 不實際輸出元件 (Fluent UI 的欄位必須直接放在清單底下，才能被清單收集)
        /// </summary>
#pragma warning disable BL0006 // 讀取 RenderTree 結構 (只讀取 BaseGridColumn 的參數)
        public static List<BaseGridColumnInfo> Discover(RenderFragment? columns)
        {
            var result = new List<BaseGridColumnInfo>();
            if (columns is null)
            {
                return result;
            }

            var builder = new RenderTreeBuilder();
            columns(builder);
            var frames = builder.GetFrames();
            for (var i = 0; i < frames.Count; i++)
            {
                var frame = frames.Array[i];
                if (frame.FrameType != RenderTreeFrameType.Component || frame.ComponentType != typeof(BaseGridColumn))
                {
                    continue;
                }

                string? key = null, width = null;
                var movable = true;
                RenderFragment? content = null;
                for (var j = i + 1; j < frames.Count && frames.Array[j].FrameType == RenderTreeFrameType.Attribute; j++)
                {
                    var attribute = frames.Array[j];
                    switch (attribute.AttributeName)
                    {
                        case nameof(BaseGridColumn.Key): key = attribute.AttributeValue as string; break;
                        case nameof(BaseGridColumn.Width): width = attribute.AttributeValue as string; break;
                        case nameof(BaseGridColumn.Movable): movable = attribute.AttributeValue is not false; break;
                        case nameof(BaseGridColumn.ChildContent): content = attribute.AttributeValue as RenderFragment; break;
                    }
                }
                if (!string.IsNullOrEmpty(key) && result.All(c => c.Key != key))
                {
                    result.Add(new BaseGridColumnInfo(key, width, movable, content));
                }
            }
            return result;
        }
#pragma warning restore BL0006

        /// <summary>
        /// 目前的欄位順序：依保存的順序排列可移動的欄位 (保存中沒有的新欄位放在最後)，不可移動的欄位依宣告順序接在最後
        /// </summary>
        public static List<string> ApplyOrder(IReadOnlyList<BaseGridColumnInfo> declared, IReadOnlyList<string>? saved)
        {
            var movable = declared.Where(c => c.Movable).Select(c => c.Key).ToList();
            var ordered = (saved ?? []).Where(movable.Contains).Distinct().ToList();
            ordered.AddRange(movable.Where(k => !ordered.Contains(k)));
            ordered.AddRange(declared.Where(c => !c.Movable).Select(c => c.Key));
            return ordered;
        }

        /// <summary>
        /// 移動欄位 (from、to 為目前順序的位置)；不可移動的欄位不能移動，也不能移到它們之間
        /// </summary>
        public static List<string> Move(IReadOnlyList<string> order, IReadOnlyList<BaseGridColumnInfo> declared, int from, int to)
        {
            var result = order.ToList();
            var movableCount = result.Count(k => declared.FirstOrDefault(c => c.Key == k)?.Movable != false);
            if (from < 0 || from >= movableCount || from == to)
            {
                return result;
            }
            to = Math.Clamp(to, 0, movableCount - 1);
            var key = result[from];
            result.RemoveAt(from);
            result.Insert(to, key);
            return result;
        }

        /// <summary>
        /// 欄寬 (CSS grid 寫法)：
        /// - 使用者調整過時，各欄依調整後的寬度 (px) 以比例 (fr) 排列，清單永遠填滿、右邊界不動 (換螢幕寬度也一樣)；
        ///   保存中沒有的新欄位用平均寬度
        /// - 沒有調整過時，依欄位的預設寬度，再其次為 BaseDataGrid 的 ColumnWidths (依宣告位置)；都沒有設定時回傳 null (平均分配)
        /// </summary>
        public static string? Template(IReadOnlyList<string> order, IReadOnlyList<BaseGridColumnInfo> declared,
            IReadOnlyDictionary<string, double>? widths, string? columnWidths)
        {
            var saved = order.Select(key => widths is not null && widths.TryGetValue(key, out var px) && px > 0 ? px : 0).ToList();
            if (saved.Any(px => px > 0))
            {
                var average = saved.Where(px => px > 0).Average();
                return string.Join(" ", saved.Select(px => $"{Math.Round(px > 0 ? px : average)}fr"));
            }

            var positional = (columnWidths ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var parts = new List<string>();
            var any = false;
            foreach (var key in order)
            {
                var index = declared.ToList().FindIndex(c => c.Key == key);
                var width = index >= 0 ? declared[index].Width ?? (index < positional.Length ? positional[index] : null) : null;
                any |= width is not null;
                parts.Add(width ?? "1fr");
            }
            return any ? string.Join(" ", parts) : null;
        }
    }
}
