using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace TreesizeKeeper.Models
{
    /// <summary>ObservableCollection with range inserts/removals that raise a single Reset.</summary>
    public sealed class RangeObservableCollection<T> : ObservableCollection<T>
    {
        public void InsertRange(int index, IList<T> items)
        {
            if (items == null || items.Count == 0) return;
            var list = (IList<T>)Items;
            for (int i = 0; i < items.Count; i++)
            {
                list.Insert(index + i, items[i]);
            }
            RaiseReset();
        }

        public void RemoveRange(int index, int count)
        {
            if (count <= 0) return;
            var list = (IList<T>)Items;
            for (int i = 0; i < count; i++)
            {
                if (index < list.Count) list.RemoveAt(index);
            }
            RaiseReset();
        }

        public void ReplaceAll(IList<T> items)
        {
            var list = (IList<T>)Items;
            list.Clear();
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++) list.Add(items[i]);
            }
            RaiseReset();
        }

        private void RaiseReset()
        {
            OnPropertyChanged(new PropertyChangedEventArgs("Count"));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}
