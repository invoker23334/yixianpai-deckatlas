using System;

namespace YxDeckAtlas
{
    // Each realm title spans its rows. The last row also carries the gap before the next realm.
    internal sealed class DeckRowLayout
    {
        internal const float Gap = 10f;
        internal readonly int Count;
        internal readonly float Height;
        readonly int _columns;
        readonly float _stride;

        internal DeckRowLayout(int cards, int columns, float cellHeight, float spacing, float padding, float minHeight)
        {
            if (columns <= 0) throw new ArgumentOutOfRangeException("columns");
            _columns = columns;
            _stride = cellHeight + spacing;
            Count = (cards + columns - 1) / columns;
            Height = Count == 0 ? 0f : Math.Max(minHeight, padding + Count * cellHeight + (Count - 1) * spacing);
        }

        internal int Start(int line) { return line * _columns; }

        internal float RowHeight(int line)
        {
            if (line + 1 < Count) return _stride;
            return Height + Gap - line * _stride;
        }
    }
}
