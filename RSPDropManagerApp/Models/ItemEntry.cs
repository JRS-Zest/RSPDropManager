using System;
using System.ComponentModel;

namespace RSPDropManagerApp.Models
{
    public class ItemEntry : INotifyPropertyChanged
    {
        private char _state;
        public char State
        {
            get => _state;
            set
            {
                if (_state != value)
                {
                    _state = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State)));
                }
            }
        }

        private string _id = string.Empty;
        public string Id
        {
            get => _id;
            set { if (_id != value) { _id = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Id))); } }
        }

        private string _category = string.Empty;
        public string Category
        {
            get => _category;
            set { if (_category != value) { _category = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Category))); } }
        }

        private string _name = string.Empty;
        public string Name
        {
            get => _name;
            set { if (_name != value) { _name = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name))); } }
        }

        public string RawLine { get; set; } = string.Empty;
        public int LineIndex { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
