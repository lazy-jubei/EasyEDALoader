using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DevExpress.Xpf.Grid;
#if !ALTIUM17
using DevExpress.LookAndFeel;
using DevExpress.Skins;
#endif
using Microsoft.Win32;

namespace EasyEDA_Loader
{
    public partial class DialogWindow : Window
    {
        private EasyedaApi Api;
        private bool _closed;
        private CancellationTokenSource cts;
        private CancellationTokenSource previewCts;
        private ObservableCollection<PartInfoViewModel> searchResults;
        private CanvasZoomPanHelper _footprintHelper;
        private CanvasZoomPanHelper _symbolHelper;
        private ComponentInfo _currentComponent;
        private EeFootprint3dModel _currentModel;
        private Root _currentRoot;

        public List<ComponentSelection> SelectedComponents { get; private set; }
        public bool CloseDocuments => closeDocumentsCheckBox?.IsChecked == true;
        public bool PlaceInSchematic => placeInSchematicCheckBox?.IsChecked == true;
        public string OutputDirectory { get; private set; }

        public DialogWindow()
        {
            InitializeComponent();
            outputDirectoryTextBox.Text = LibraryOutput.PreferredDirectory();
#if ALTIUM17
            // DevExpress 15.2 accepts numeric column widths only.
            resultsGrid.SizeChanged += (s, e) => descriptionColumn.Width = Math.Max(200, resultsGrid.ActualWidth - 290);
#else
            var width = TypeDescriptor.GetProperties(descriptionColumn)["Width"];
            descriptionColumn.SetValue(BaseColumn.WidthProperty, width.Converter.ConvertFromInvariantString("*"));
#endif
            
            Api = new EasyedaApi();
            cts = new CancellationTokenSource();
            previewCts = new CancellationTokenSource();
            searchResults = new ObservableCollection<PartInfoViewModel>();
            SelectedComponents = new List<ComponentSelection>();
            
            resultsGrid.ItemsSource = searchResults;
            
            resultsGrid.SelectionChanged += ResultsGrid_SelectionChanged;

            _footprintHelper = new CanvasZoomPanHelper(footprintCanvas);
            footprintCanvasView.ScrollChanged += (s, e) =>
            {
                if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0)
                    _footprintHelper.FitToBoundingBox();
            };

            _symbolHelper = new CanvasZoomPanHelper(symbolCanvas, minimumLineWidth: 1.25);
            symbolCanvasView.ScrollChanged += (s, e) =>
            {
                if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0)
                    _symbolHelper.FitToBoundingBox();
            };
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Apply Altium theme colors after window is loaded
            ApplyAltiumTheme();
        }

        private void ApplyAltiumTheme()
        {
#if CIRCUITMAKER
            mainGrid.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty,
                Altium.Controls.Wpf.Resources.ResourceKeys.PanelBackgroundKey);
#elif ALTIUM17
            // AD17's WPF libraries do not include the newer WinForms skin API.
            mainGrid.Background = SystemColors.WindowBrush;
            ApplyColorToTextBlocks(mainGrid, SystemColors.WindowTextBrush);
#else
            try
            {
                // Get Altium's skin colors
                var lookAndFeel = new UserLookAndFeel(this);
                var skin = CommonSkins.GetSkin(lookAndFeel);
                
                if (skin != null)
                {
                    // Apply background color to main grid
                    var windowColor = skin.Colors.GetColor("Window");
                    var mainGrid = (System.Windows.Controls.Grid)this.Content;
                    mainGrid.Background = new SolidColorBrush(Color.FromArgb(
                        windowColor.A, windowColor.R, windowColor.G, windowColor.B));
                    
                    // Apply text color to all TextBlocks
                    var textColor = skin.Colors.GetColor("WindowText");
                    var textBrush = new SolidColorBrush(Color.FromArgb(
                        textColor.A, textColor.R, textColor.G, textColor.B));
                    
                    // Set foreground for the window (will cascade to children)
                    this.Resources[SystemColors.WindowTextBrushKey] = textBrush;
                    
                    // Apply to TextBlocks directly
                    ApplyColorToTextBlocks(mainGrid, textBrush);
                }
            }
            catch
            {
                // If theme detection fails, use dark colors as fallback
                var mainGrid = (System.Windows.Controls.Grid)this.Content;
                mainGrid.Background = new SolidColorBrush(Color.FromRgb(45, 45, 48));
                
                var textBrush = new SolidColorBrush(Color.FromRgb(241, 241, 241));
                ApplyColorToTextBlocks(mainGrid, textBrush);
            }
#endif
        }

        private void ApplyColorToTextBlocks(System.Windows.DependencyObject parent, SolidColorBrush brush)
        {
            int childCount = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < childCount; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                
                if (child is System.Windows.Controls.TextBlock textBlock)
                {
                    textBlock.Foreground = brush;
                }
                else if (child is System.Windows.Controls.ContentControl contentControl)
                {
                    contentControl.Foreground = brush;
                }
                
                // Recursively apply to children
                ApplyColorToTextBlocks(child, brush);
            }
        }

        private void ResultsGrid_SelectionChanged(object sender, GridSelectionChangedEventArgs e)
        {
            UpdateAddButtonState();
        }

        private async void ResultsGrid_CurrentItemChanged(object sender, CurrentItemChangedEventArgs e)
        {
            if (_closed) return;
            previewCts?.Cancel();
            previewCts?.Dispose();
            previewCts = new CancellationTokenSource();

            if (e.NewItem is PartInfoViewModel partViewModel)
            {
                await LoadPreviewAsync(partViewModel, previewCts.Token);
            }
            else
            {
                ClearPreview();
            }
        }

        private void ShowDetails(EasyedaApi.PartInfo part)
        {
            detailsGrid.Children.Clear();
            detailsGrid.RowDefinitions.Clear();
            previewTitle.Text = string.IsNullOrWhiteSpace(part?.Name) ? "Preview" : part.Name;

            void AddRow(string name, System.Windows.Documents.Inline value)
            {
                int row = detailsGrid.RowDefinitions.Count;
                detailsGrid.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = GridLength.Auto });
                var label = new System.Windows.Controls.TextBlock { Text = name, Opacity = 0.7 };
                var text = new System.Windows.Controls.TextBlock(value);
                System.Windows.Controls.Grid.SetColumn(text, 1);
                foreach (var block in new[] { label, text })
                {
                    block.TextWrapping = TextWrapping.Wrap;
                    block.Margin = new Thickness(0, 0, 8, 4);
                    System.Windows.Controls.Grid.SetRow(block, row);
                    detailsGrid.Children.Add(block);
                }
            }

            foreach (var detail in PartDetails.GetSummary(part))
                AddRow(detail.Key, new System.Windows.Documents.Run(detail.Value));

            if (PartDetails.GetDatasheet(part) is Uri datasheet)
            {
                var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("Open in browser"))
                {
                    Foreground = new SolidColorBrush(Color.FromRgb(74, 158, 219)),
                    ToolTip = datasheet.AbsoluteUri
                };
                link.Click += (s, e) =>
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(datasheet.AbsoluteUri) { UseShellExecute = true }); }
                    catch (Exception ex) { RuntimeDiagnostics.Error("Open datasheet", ex); }
                };
                AddRow("Datasheet", link);
            }

            foreach (var specification in PartDetails.GetSpecifications(part))
                AddRow(specification.Key, new System.Windows.Documents.Run(specification.Value));
        }

        private void ShowThumbnail(BitmapSource thumbnail)
        {
            thumbnailImage.Source = thumbnail;
            thumbnailViewbox.Visibility = thumbnail == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private async Task LoadPreviewAsync(PartInfoViewModel partViewModel, CancellationToken cancellationToken)
        {
            try
            {
                ShowDetails(partViewModel.PartInfo);
                ShowThumbnail(null);
                symbolCanvas.Children.Clear();
                footprintCanvas.Children.Clear();
                _currentComponent = null;
                _currentModel = null;
                _currentRoot = null;
                saveModelButton.IsEnabled = false;

                var root = await Api.GetComponentJsonAsync(partViewModel.PartInfo.Part, cancellationToken);

                if (cancellationToken.IsCancellationRequested)
                    return;

                if (root?.Component != null)
                {
                    _currentComponent = root.Component;
                    _currentRoot = root;

                if (_currentComponent.Symbol?.Shapes != null)
                {
                    SymbolDrawing.DrawComponent(symbolCanvas, _currentComponent.Symbol.Shapes);
                    _ = symbolCanvas.Dispatcher.InvokeAsync(() =>
                    {
                        _symbolHelper.FitToBoundingBox();
                    }, DispatcherPriority.Loaded);
                }

                    if (_currentComponent.PackageDetail?.Footprint != null)
                    {
                        var eeFootprint = _currentComponent.PackageDetail.Footprint;
                        _currentModel = eeFootprint.GetModel();

                        if (!_closed) saveModelButton.IsEnabled = _currentModel != null;

                        EeFootprintContext ctx = new EeFootprintContext
                        {
                            Box = eeFootprint.BoundingBox,
                            Layers = eeFootprint.Layers,
                            CancelToken = cancellationToken,
                            Exception = null,
                        };

                        eeFootprint.DrawToCanvas(footprintCanvas, ctx);
                        
                        if (cancellationToken.IsCancellationRequested)
                            return;

                        _ = footprintCanvas.Dispatcher.InvokeAsync(() =>
                        {
                            _footprintHelper.FitToBoundingBox();
                        }, DispatcherPriority.Loaded);
                    }

                    // The thumbnail server refuses some requests, so prefer the photo from the search result.
                    string photo = partViewModel.PartInfo.ImageUrl;
                    if (string.IsNullOrEmpty(photo)) photo = _currentComponent.Thumb;
                    if (!string.IsNullOrEmpty(photo))
                    {
                        try
                        {
                            var thumbnail = await Api.LoadPngAsync(photo, cancellationToken);
                            
                            if (cancellationToken.IsCancellationRequested)
                                return;

                            if (thumbnail != null)
                            {
                                ShowThumbnail(thumbnail);
                                thumbnailImage.MaxWidth = thumbnail.Width;
                                thumbnailImage.MaxHeight = thumbnail.Height;
                            }
                        }
                        catch (OperationCanceledException)
                        {
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
        }

        private void ClearPreview()
        {
            ShowDetails(null);
            ShowThumbnail(null);
            symbolCanvas.Children.Clear();
            footprintCanvas.Children.Clear();
            _currentComponent = null;
            _currentModel = null;
            _currentRoot = null;
            saveModelButton.IsEnabled = false;
        }

        public void UpdateAddButtonState()
        {
            if (_closed) return;
            addToLibraryButton.IsEnabled = searchButton.IsEnabled && searchResults.Any(p => p.AddToLibrary);
        }

        private async void SearchButton_Click(object sender, RoutedEventArgs e)
        {
            if (_closed || !searchButton.IsEnabled)
                return;
            var token = cts.Token;
            if (string.IsNullOrWhiteSpace(searchTextBox.Text))
            {
                MessageBox.Show("Please enter a part number to search.", "Search Required", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            searchButton.IsEnabled = false;
            addToLibraryButton.IsEnabled = false;
            searchResults.Clear();

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;

                // Run the API call on a background thread
                var searchText = searchTextBox.Text;
                var results = await Api.SearchProductInfoAsync(searchText, token);
                if (token.IsCancellationRequested) return;

                // Add results on the UI thread
                if (results != null && results.Count > 0)
                {
                    foreach (var part in results)
                    {
                        searchResults.Add(new PartInfoViewModel(part, this));
                    }
                }
                else
                {
                    MessageBox.Show("No results found.", "Search", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (_closed) return;
                MessageBox.Show($"Search failed: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
                if (!_closed) searchButton.IsEnabled = true;
            }
        }

        private void SearchTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SearchButton_Click(sender, e);
            }
        }

        private void BrowseOutputButton_Click(object sender, RoutedEventArgs e)
        {
            using var picker = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Choose the directory for the component library folders.",
                SelectedPath = outputDirectoryTextBox.Text,
                ShowNewFolderButton = true
            };
            if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                outputDirectoryTextBox.Text = picker.SelectedPath;
        }

        private async void AddToLibraryButton_Click(object sender, RoutedEventArgs e)
        {
            if (_closed || !addToLibraryButton.IsEnabled) return;
            var token = cts.Token;
            var selectedParts = searchResults.Where(p => p.AddToLibrary).ToList();
            
            if (selectedParts.Count == 0)
            {
                MessageBox.Show("Please select at least one component to add.", "No Selection", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            addToLibraryButton.IsEnabled = false;
            searchButton.IsEnabled = false;
            outputDirectoryTextBox.IsEnabled = false;
            browseOutputButton.IsEnabled = false;

            try
            {
                string output = LibraryOutput.NormalizeDirectory(outputDirectoryTextBox.Text);
                Mouse.OverrideCursor = Cursors.Wait;
                SelectedComponents.Clear();

                var failures = new List<string>();
                foreach (var partViewModel in selectedParts)
                {
                    var partInfo = partViewModel.PartInfo;
                    try
                    {
                        var root = await Api.GetComponentJsonAsync(partInfo.Part, token);
                        token.ThrowIfCancellationRequested();
                        if (root?.Component == null)
                            throw new InvalidDataException("No component data was returned.");
                        var component = root.Component;
                        var has3dModel = component.PackageDetail?.Footprint?.GetModel() != null;
                        var hasFootprint = component.PackageDetail?.Footprint != null;

                        // Update the view model with actual data
                        partViewModel.HasFootprint = hasFootprint;
                        partViewModel.Has3d = has3dModel;

                        SelectedComponents.Add(new ComponentSelection
                        {
                            PartInfo = partInfo,
                            Root = root
                        });
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        failures.Add($"{partInfo.Part}: {ex.GetBaseException().Message}");
                        RuntimeDiagnostics.Error($"Fetch {partInfo.Part}", ex);
                    }
                }

                if (SelectedComponents.Count == 0)
                    throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
                if (failures.Count > 0)
                    MessageBox.Show(this, string.Join(Environment.NewLine, failures), "Components skipped",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                OutputDirectory = output;
                DialogResult = true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (_closed) return;
                MessageBox.Show($"Failed to load component data: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
                if (!_closed)
                {
                    searchButton.IsEnabled = true;
                    outputDirectoryTextBox.IsEnabled = true;
                    browseOutputButton.IsEnabled = true;
                    UpdateAddButtonState();
                }
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private async void SaveModelButton_Click(object sender, RoutedEventArgs e)
        {
            var model = _currentModel;
            if (_closed || model == null)
                return;
            var token = cts.Token;

            var saveFileDialog = new SaveFileDialog
            {
                Title = "Save Model File As",
                Filter = "STEP Files (*.step)|*.step|All Files (*.*)|*.*",
                FileName = $"{model.Name}.step",
                DefaultExt = "step"
            };

            bool? result = saveFileDialog.ShowDialog();
            if (result == true)
            {
                saveModelButton.IsEnabled = false;
                try
                {
                    Mouse.OverrideCursor = Cursors.Wait;

                    var modelData = await Api.LoadModelAsync(model.Uuid, token);
                    if (token.IsCancellationRequested) return;

                    if (modelData != null && modelData.Length > 0)
                    {
                        File.WriteAllBytes(saveFileDialog.FileName, modelData);
                        MessageBox.Show($"Model saved successfully to {saveFileDialog.FileName}", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        MessageBox.Show("Failed to download model data.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    if (_closed) return;
                    MessageBox.Show($"Failed to save model: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    Mouse.OverrideCursor = null;
                    if (!_closed) saveModelButton.IsEnabled = _currentModel != null;
                }
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel) return;
            _closed = true;
            Mouse.OverrideCursor = null;
            cts?.Cancel();
            previewCts?.Cancel();
        }

        protected override void OnClosed(EventArgs e)
        {
            cts?.Dispose();
            previewCts?.Dispose();
            base.OnClosed(e);
        }
    }

    public class PartInfoViewModel : INotifyPropertyChanged
    {
        private bool _addToLibrary;
        private bool _hasFootprint;
        private bool _has3d;
        private readonly DialogWindow _parentWindow;

        public EasyedaApi.PartInfo PartInfo { get; }

        public bool AddToLibrary
        {
            get => _addToLibrary;
            set
            {
                if (_addToLibrary != value)
                {
                    _addToLibrary = value;
                    OnPropertyChanged(nameof(AddToLibrary));
                    _parentWindow?.UpdateAddButtonState();
                }
            }
        }

        public bool HasFootprint
        {
            get => _hasFootprint;
            set
            {
                if (_hasFootprint != value)
                {
                    _hasFootprint = value;
                    OnPropertyChanged(nameof(HasFootprint));
                }
            }
        }

        public bool Has3d
        {
            get => _has3d;
            set
            {
                if (_has3d != value)
                {
                    _has3d = value;
                    OnPropertyChanged(nameof(Has3d));
                }
            }
        }

        public string Name => PartInfo.Name ?? PartInfo.Part;
        public string Description => PartInfo.Description ?? "";

        public PartInfoViewModel(EasyedaApi.PartInfo partInfo, DialogWindow parentWindow)
        {
            PartInfo = partInfo;
            _parentWindow = parentWindow;
            _hasFootprint = partInfo.HasFootprint;
            _has3d = partInfo.Has3d;
            _addToLibrary = false;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
