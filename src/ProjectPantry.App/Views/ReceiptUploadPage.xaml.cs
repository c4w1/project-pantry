// Views/ReceiptUploadPage.xaml.cs
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.ViewModels;

using Windows.ApplicationModel.DataTransfer;

namespace ProjectPantry.App.Views;

public sealed partial class ReceiptUploadPage : Page
{
    private Microsoft.UI.Xaml.Media.Brush? _idleBrush;

    public ReceiptUploadViewModel ViewModel { get; }

    public ReceiptUploadPage()
    {
        // Keep the transient ViewModel with this page, so going Back from classification
        // returns to the scan and the lines the user edited.
        NavigationCacheMode = NavigationCacheMode.Required;

        ViewModel = App.GetService<ReceiptUploadViewModel>();   // before InitializeComponent
        InitializeComponent();
        _idleBrush = DropZone.BorderBrush;                      // after InitializeComponent
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // A cached page is reused by new navigations too. "Import another" and the
        // nav item start a clean import; only Back returns to the scan.
        if (e.NavigationMode == NavigationMode.New)
            ClearReceipt();
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
                ViewMode = Windows.Storage.Pickers.PickerViewMode.Thumbnail
            };
            foreach (var ext in ReceiptUploadViewModel.AllowedExtensions)
                picker.FileTypeFilter.Add(ext);

            // Unpackaged WinUI 3 requires the picker be tied to a window handle.
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            var file = await picker.PickSingleFileAsync();
            if (file is not null) Accept(file.Path);
        }
        catch (Exception ex)
        {
            ReportFileFailure(ex);
        }
    }

    private bool CanAcceptDrop(DragEventArgs e) => !ViewModel.SubmitCommand.IsRunning && e.DataView.Contains(StandardDataFormats.StorageItems);

    private void Page_DragEnter(object sender, DragEventArgs e)
    {
        if (!CanAcceptDrop(e)) return;
        DropZone.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
    }

    private void Page_DragOver(object sender, DragEventArgs e)
    {
        if (!CanAcceptDrop(e))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Drop to upload";
    }

    private void Page_DragLeave(object sender, DragEventArgs e) =>
        DropZone.BorderBrush = _idleBrush;

    private async void Page_Drop(object sender, DragEventArgs e)
    {
        DropZone.BorderBrush = _idleBrush;
        if (!CanAcceptDrop(e)) return;

        DragOperationDeferral? deferral = null;
        try
        {
            deferral = e.GetDeferral();                       // we await below, so hold the drop open
            var items = await e.DataView.GetStorageItemsAsync();
            if (items.FirstOrDefault() is Windows.Storage.StorageFile file) Accept(file.Path);
        }
        catch (Exception ex)
        {
            ReportFileFailure(ex);
        }
        finally { deferral?.Complete(); }
    }

    // These handlers are async void: an exception escaping one would end the app.
    private void ReportFileFailure(Exception exception)
    {
        ViewModel.ReportFileFailure(exception);
        Preview.Source = null;
    }

    private void Accept(string path)
    {
        // Set the preview from the result, so a rejected file can't leave a stale image behind.
        Preview.Source = ViewModel.SetReceiptFile(path)
            ? new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(path))
            : null;
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => ClearReceipt();

    private void ClearReceipt()
    {
        ViewModel.Clear();
        Preview.Source = null;
    }
}