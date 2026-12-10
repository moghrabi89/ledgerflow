using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using LedgerFlow.Desktop.ViewModels;
using Microsoft.Win32;

namespace LedgerFlow.Desktop.Views;

public partial class DocumentEvidencePanelView : UserControl
{
    public DocumentEvidencePanelView()
    {
        InitializeComponent();
    }

    private DocumentEvidencePanelViewModel? ViewModel =>
        DataContext as DocumentEvidencePanelViewModel;

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel)
        {
            await viewModel.RefreshAsync();
        }
    }

    private async void EvidenceGrid_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (ViewModel is { SelectedEvidence: not null } viewModel)
        {
            await viewModel.LoadVersionsAsync();
        }
    }

    private async void Attach_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var dialog = EvidenceOpenDialog("Attach supporting evidence");
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            await viewModel.AttachAsync(dialog.FileName);
        }
    }

    private async void AddVersion_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var dialog = EvidenceOpenDialog("Add immutable evidence version");
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            await viewModel.AddVersionAsync(dialog.FileName);
        }
    }

    private async void Verify_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel)
        {
            await viewModel.VerifySelectedAsync();
        }
    }

    private async void SaveVerifiedCopy_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var fileName = SelectedFileName(viewModel);
        var dialog = new SaveFileDialog
        {
            Title = "Save verified evidence copy",
            FileName = fileName,
            AddExtension = true,
            OverwritePrompt = true
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            await viewModel.SaveVerifiedCopyAsync(dialog.FileName);
        }
    }

    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var verified = await viewModel.LoadVerifiedContentAsync();
        if (verified is null)
        {
            return;
        }

        if (verified.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = new MemoryStream(verified.Content, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();

            var image = new Image
            {
                Source = bitmap,
                Stretch = System.Windows.Media.Stretch.Uniform
            };
            var viewer = new ScrollViewer
            {
                Content = image,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            new Window
            {
                Owner = Window.GetWindow(this),
                Title = $"Verified evidence preview — {verified.FileName}",
                Width = 900,
                Height = 700,
                Content = viewer
            }.ShowDialog();
            return;
        }

        if (verified.ContentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(verified.ContentType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(verified.ContentType, "application/xml", StringComparison.OrdinalIgnoreCase))
        {
            const int maximumPreviewBytes = 1024 * 1024;
            if (verified.Content.Length > maximumPreviewBytes)
            {
                MessageBox.Show(
                    Window.GetWindow(this),
                    "The verified text evidence is larger than the 1 MiB in-memory preview limit. Use Save Verified Copy instead.",
                    "Supporting Evidence",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var text = System.Text.Encoding.UTF8.GetString(verified.Content);
            var textBox = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                AcceptsReturn = true,
                AcceptsTab = true,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            new Window
            {
                Owner = Window.GetWindow(this),
                Title = $"Verified evidence preview — {verified.FileName}",
                Width = 900,
                Height = 700,
                Content = textBox
            }.ShowDialog();
            return;
        }

        MessageBox.Show(
            Window.GetWindow(this),
            $"The content passed SHA-256 verification, but in-memory preview is not available for {verified.ContentType}. Use Save Verified Copy to open it with an authorized local application.",
            "Supporting Evidence",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private static OpenFileDialog EvidenceOpenDialog(string title) =>
        new()
        {
            Title = title,
            CheckFileExists = true,
            Multiselect = false,
            Filter =
                "Evidence files|*.pdf;*.png;*.jpg;*.jpeg;*.gif;*.txt;*.csv;*.xml;*.json|All files|*.*"
        };

    private static string SelectedFileName(
        DocumentEvidencePanelViewModel viewModel)
    {
        var name =
            viewModel.SelectedVersion?.FileName ??
            viewModel.SelectedEvidence?.LatestVersion.FileName ??
            "evidence.bin";
        var safeName = Path.GetFileName(name);
        return string.IsNullOrWhiteSpace(safeName)
            ? "evidence.bin"
            : safeName;
    }
}
