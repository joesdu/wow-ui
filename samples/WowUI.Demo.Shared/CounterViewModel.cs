using WowUI.Mvvm;

namespace WowUI.Demo.Shared;

public sealed class CounterViewModel : ObservableObject
{
    private int _count;
    private string _title = "WowUI Token + NImpeller Demo";

    public int Count
    {
        get => _count;
        set
        {
            if (SetProperty(ref _count, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public string Summary => $"Count = {Count}";
    public RelayCommand IncrementCommand { get; }

    public CounterViewModel()
    {
        IncrementCommand = new RelayCommand(() => Count++);
    }
}
