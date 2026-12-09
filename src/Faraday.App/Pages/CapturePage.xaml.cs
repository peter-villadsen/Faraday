using Faraday.App.ViewModels;

namespace Faraday.App.Pages;

public partial class CapturePage : ContentPage
{
    private readonly CaptureViewModel _vm;

    public CapturePage(CaptureViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.RefreshAsync();
    }
}
