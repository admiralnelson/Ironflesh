namespace Ironflesh;

/// <summary>
/// Keeps the last <see cref="Capacity"/> items and counts every item ever added, so a reader can ask for the items
/// added since an earlier <see cref="Total"/> (the in-game tests do this for the Veteran messages, log lines and
/// battle records). Main thread only, like the campaign behaviours that own it.
/// </summary>
internal sealed class RecentBuffer<T>
{
    private readonly Queue<T> _items = new();

    public RecentBuffer(int capacity)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
    }

    public int Capacity { get; }

    /// <summary>Number of items ever added, including those already dropped.</summary>
    public long Total { get; private set; }

    /// <summary>The kept items, oldest first.</summary>
    public IReadOnlyList<T> Items => _items.ToList();

    public void Add(T item)
    {
        _items.Enqueue(item);
        Total++;
        while (_items.Count > Capacity)
            _items.Dequeue();
    }

    /// <summary>
    /// The items added after <see cref="Total"/> was <paramref name="totalBefore"/>, oldest first. If more were added
    /// than the buffer keeps, only the kept ones are returned (<see cref="Lost"/> tells how many are missing).
    /// </summary>
    public IReadOnlyList<T> Since(long totalBefore)
    {
        long added = Total - Math.Max(0L, totalBefore);
        if (added <= 0)
            return Array.Empty<T>();
        int take = (int)Math.Min(added, _items.Count);
        return _items.Skip(_items.Count - take).ToList();
    }

    /// <summary>How many items added after <paramref name="totalBefore"/> were already dropped.</summary>
    public long Lost(long totalBefore) => Math.Max(0L, Total - Math.Max(0L, totalBefore) - _items.Count);
}
