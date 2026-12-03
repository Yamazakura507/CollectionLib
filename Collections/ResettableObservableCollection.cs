using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace CollectionLib.Collections;

/// <summary>
/// Observable collection optimized for replacing a calculated view in one notification.
/// </summary>
public sealed class ResettableObservableCollection<T> : ObservableCollection<T>
{
    /// <summary>
    /// Replaces the complete contents and raises one Reset notification.
    /// </summary>
    /// <param name="items">The items that become the new collection contents.</param>
    public void ReplaceAll(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        CheckReentrancy();
        Items.Clear();

        if (Items is List<T> target && items is ICollection<T> batch) target.AddRange(batch);
        else
        {
            for (int index = 0; index < items.Count; index++) Items.Add(items[index]);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}