 using Microsoft.Win32;
 using System;
 using System.Collections.Generic;
 using System.IO;
 using System.Linq;
 using System.Security.Cryptography;
 using System.Text.Json;
 using System.Text.Json.Serialization;
 using System.Windows;
 using System.Windows.Controls;
 using System.Windows.Input;
 using System.Windows.Media;
 using System.Windows.Media.Imaging;
 using System.Windows.Shapes;

 namespace TabletopMap {
 
 public partial class MainWindow : Window {

 // Grid parameters — kept in sync with TextBoxes
 private double _cellSize = 50;
 private double _offsetX = 0;
 private double _offsetY = 0;

 // Remember the world-space top-left of the last tile you clicked
 private double? _selectedTileX;
 private double? _selectedTileY;

 // Pan/zoom & drag
 private Point? _panningStart;
 private FrameworkElement? _draggingElt;
 private Point _dragStartLayer;
 
 // Selection
 private FrameworkElement? _selectedElt;
 private Token? _selectedToken;
 
 private Rectangle? _selectedTileOutline;
 
 // Tokens
 private readonly List<Token> _tokens = new();
 
 // Dice roller
 private int _dieSides = 20; // default d20
 
 public MainWindow() {
   InitializeComponent();
   Loaded += OnLoaded;     // wait until XAML is fully built
 }

 private void OnLoaded(object? s, RoutedEventArgs e)
 {
  RedrawGrid();
 }

 private Point GetSpawnXY()
 {
   if (_selectedTileX.HasValue && _selectedTileY.HasValue)
     return new Point(_selectedTileX.Value, _selectedTileY.Value);
   // Fallback: top-left of the grid
   return new Point(_offsetX, _offsetY);
 }

 private static bool IsSquareImage(string path, out int width, out int height)
 {
   width = height = 0;
   try
   {
     using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
     // Force a fresh decode; avoid WPF's URI cache surprises
     var decoder = BitmapDecoder.Create(
       fs,
       BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat,
       BitmapCacheOption.OnLoad);

     var frame = decoder.Frames[0];
     width = frame.PixelWidth;
     height = frame.PixelHeight;

     // allow a 1-pixel tolerance just in case
       return Math.Abs(width - height) <= 1;
     }
     catch
     {
       return false;
     }
 }

 // ================= FILE / IMAGE LOADING =================
 private void OnOpenImage(object? sender, RoutedEventArgs e) {
   var dlg = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp" };
   if (dlg.ShowDialog() == true) {
   MapImage.Source = new BitmapImage(new Uri(dlg.FileName));
   if (MapImage.Source is BitmapSource bmp)
   {
     World.Width = bmp.PixelWidth;
     World.Height = bmp.PixelHeight;
   }
   RedrawGrid();
   }
 }
 
 // ================= GRID RENDERING =================
 private void OnGridParamChanged(object sender, TextChangedEventArgs e)
 {
   if (!IsLoaded) return;

   if (CellSizeBox == null || OffsetXBox == null || OffsetYBox == null)
     return;

   if (double.TryParse(CellSizeBox.Text, out var cs)) _cellSize = Math.Max(4, cs);
   if (double.TryParse(OffsetXBox.Text, out var ox)) _offsetX = ox;
   if (double.TryParse(OffsetYBox.Text, out var oy)) _offsetY = oy;

   RedrawGrid();

   // Defer until after layout/render so TokenLayer is definitely there
   Dispatcher.BeginInvoke(new Action(() =>
   {
     if (TokenLayer == null) return;

     foreach (var fe in TokenLayer.Children.OfType<FrameworkElement>())
       if (fe.Tag is Token t) ApplyTokenVisual(fe, t);

       UpdateSelectionVisuals();
   }));
 }

 private void RedrawGrid()
 {
   if (GridLayer == null || MapImage == null) return;
   GridLayer.Children.Clear();
   if (MapImage.Source is not BitmapSource bmp) return;

    double w = bmp.PixelWidth, h = bmp.PixelHeight;
    for (double x = _offsetX; x <= w; x += _cellSize)
    {
        GridLayer.Children.Add(new Line
        {
            X1 = x,
            Y1 = 0,
            X2 = x,
            Y2 = h,
            Stroke = Brushes.White,
            StrokeThickness = 0.5,
            Opacity = 0.35,
            SnapsToDevicePixels = true
        });
    }
    for (double y = _offsetY; y <= h; y += _cellSize)
    {
        GridLayer.Children.Add(new Line
        {
            X1 = 0,
            Y1 = y,
            X2 = w,
            Y2 = y,
            Stroke = Brushes.White,
            StrokeThickness = 0.5,
            Opacity = 0.35,
            SnapsToDevicePixels = true
        });
    }
}

 // ================= PAN & ZOOM =================
 private void OnMouseWheel(object sender, MouseWheelEventArgs e) {
   var pos = e.GetPosition((UIElement)sender);
   double factor = e.Delta > 0 ? 1.1 : 1.0 / 1.1;
   Zoom.CenterX = pos.X; Zoom.CenterY = pos.Y;
   Zoom.ScaleX *= factor; Zoom.ScaleY *= factor;
   e.Handled = true;
 }

 private void OnMouseDown(object sender, MouseButtonEventArgs e) {
   if (e.ChangedButton == MouseButton.Middle) {
   _panningStart = e.GetPosition(this);
   Mouse.Capture((IInputElement)sender);
   return;
   }
   if (e.ChangedButton == MouseButton.Left) {
   if (e.OriginalSource is FrameworkElement fe && fe.Tag is Token t) {
   // select token for drag
   _draggingElt = fe; _dragStartLayer = e.GetPosition(TokenLayer);
   SelectToken(fe, t);
   } else {
   // select tile under mouse
   var pos = e.GetPosition(TokenLayer);
   ClearTokenSelection();
   SelectGridTile(pos);   // sets SelectedInfoText to "Tile (col, row)"
   }
   return;
   }
   if (e.ChangedButton == MouseButton.Right) {
   if (e.OriginalSource is FrameworkElement fe && fe.Tag is Token t) {
   SelectToken(fe, t);
   ShowContextMenuForToken(fe, t, e);
   }
   }
 }
 
 private void OnMouseUp(object sender, MouseButtonEventArgs e) {
   if (e.ChangedButton == MouseButton.Middle) { _panningStart = null;
   Mouse.Capture(null); return; }
   if (e.ChangedButton == MouseButton.Left && _draggingElt is
   FrameworkElement fe && fe.Tag is Token t) {
   if (SnapCheck.IsChecked == true) SnapToGrid(fe, t);
   _draggingElt = null;
   }
 }

 private void OnMouseMove(object sender, MouseEventArgs e) {
   // show mouse tile coordinates
   var pos = e.GetPosition(TokenLayer);
   UpdateTileCoordText(pos);
   if (_panningStart is Point start && e.MiddleButton ==
   MouseButtonState.Pressed) {
   var now = e.GetPosition(this);
   Pan.X += now.X-start.X; Pan.Y += now.Y-start.Y; _panningStart =
   now; return;
   }
   if (_draggingElt is FrameworkElement fe && e.LeftButton ==
   MouseButtonState.Pressed) {
   var now = e.GetPosition(TokenLayer);
   var delta = now-_dragStartLayer;
   Canvas.SetLeft(fe, Canvas.GetLeft(fe) + delta.X);
   Canvas.SetTop(fe, Canvas.GetTop(fe) + delta.Y);
   _dragStartLayer = now;
   if (fe.Tag is Token t) { t.X = Canvas.GetLeft(fe); t.Y =
   Canvas.GetTop(fe); UpdateSelectedInfoText(); }
   }
 }

 private void UpdateTileCoordText(Point layerPos) {
   if (_cellSize <= 0) { TileCoordText.Text = string.Empty; return; }
   int col = (int)Math.Floor((layerPos.X-_offsetX) / _cellSize);
   int row = (int)Math.Floor((layerPos.Y-_offsetY) / _cellSize);
   TileCoordText.Text = $"({col}, {row})";
 }

 private void SelectGridTile(Point layerPos) {
   if (SelectionLayer == null) return;
   SelectionLayer.Children.Clear();
   int col = (int)Math.Floor((layerPos.X-_offsetX) / _cellSize);
   int row = (int)Math.Floor((layerPos.Y-_offsetY) / _cellSize);
 
   double x = _offsetX + col * _cellSize;
   double y = _offsetY + row * _cellSize;
   _selectedTileOutline = new Rectangle {
   Width = _cellSize, Height = _cellSize,
   Stroke = Brushes.White, StrokeThickness = 2, Fill = Brushes.Transparent
   };
   Canvas.SetLeft(_selectedTileOutline, x);
   Canvas.SetTop(_selectedTileOutline, y);
   SelectionLayer.Children.Add(_selectedTileOutline);
   SelectedInfoText.Text = $"Tile ({col}, {row})";

   _selectedTileX = x;
   _selectedTileY = y;
   }
 
 private void SnapToGrid(FrameworkElement fe, Token t) {
   double x = Canvas.GetLeft(fe); double y = Canvas.GetTop(fe);
   double snappedX = Math.Round((x-_offsetX) / _cellSize) * _cellSize +
   _offsetX;
   double snappedY = Math.Round((y-_offsetY) / _cellSize) * _cellSize +
   _offsetY;
   Canvas.SetLeft(fe, snappedX); Canvas.SetTop(fe, snappedY);
   t.X = snappedX; t.Y = snappedY;
   UpdateSelectedInfoText();
 }

 // ================= TOKENS =================
 private void OnAddUnit(object? s, RoutedEventArgs e)
 {
   var p = GetSpawnXY();
   var t = new Token
   {
   Kind = TokenKind.Unit,
   Faction = Faction.Foe, // default; can change via menu
   SizeCells = 1,
   X = p.X,
   Y = p.Y,
   Altitude = 0
   };
   if (!EnsureSinglePlayerOnAdd(t)) return;
   AddTokenVisual(t);
 }
 
 private void OnAddProp(object? s, RoutedEventArgs e)
 {
   var p = GetSpawnXY();
   var t = new Token
   {
   Kind = TokenKind.Prop,
   Faction = Faction.Prop,
   SizeCells = 1,
   X = p.X,
   Y = p.Y,
   Altitude = null
   };
   AddTokenVisual(t);
 }

 private bool EnsureSinglePlayerOnAdd(Token t) {
   if (t.Kind == TokenKind.Unit && t.Faction == Faction.Player &&
   _tokens.Any(x => x.Kind==TokenKind.Unit && x.Faction==Faction.Player)) {
   MessageBox.Show("Only one green player unit is allowed.", "Rule",
   MessageBoxButton.OK, MessageBoxImage.Information);
   return false;
   }
   return true;
 }

 private void AddTokenVisual(Token t)
 {
   if (TokenLayer == null)
   {   // could happen before Loaded
   // Defer until the UI is ready
   Dispatcher.BeginInvoke(new Action(() => AddTokenVisual(t)));

   return;
   }

   _tokens.Add(t);
   var rect = new Rectangle { Tag = t };
   ApplyTokenVisual(rect, t);
   rect.MouseLeftButtonDown += (s, e) => { SelectToken(rect, t); };
   Canvas.SetLeft(rect, t.X); Canvas.SetTop(rect, t.Y);
   TokenLayer.Children.Add(rect);

   if (!string.IsNullOrWhiteSpace(t.Label)) CreateOrUpdateLabel(rect, t);

   Panel.SetZIndex(rect, 0);
   if (t._labelElement != null) Panel.SetZIndex(t._labelElement, 1);
 }
 
 private void ApplyTokenVisual(FrameworkElement fe, Token t) {
   double sizePx = Math.Max(1, t.SizeCells) * _cellSize * 1.0;
   if (fe is Rectangle r) {
   r.Width = sizePx; r.Height = sizePx; r.Fill = CreateFillBrush(t);
   var outline = GetFactionColor(t.Faction);
   r.StrokeThickness = 2; r.Stroke = new SolidColorBrush(outline);
   }
   // update label position if any
   CreateOrUpdateLabel(fe, t, onlyIfExists:true);
 }

 private Brush CreateFillBrush(Token t)
 {
   try
   {
   var path = t.TexturePath;
   if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
   {
   // Load bytes → MemoryStream → decode first frame
   byte[] bytes = File.ReadAllBytes(path);
   using var ms = new MemoryStream(bytes);

   // IMPORTANT: Do NOT use IgnoreImageCache here; it’s for URI-based loads.
   var decoder = BitmapDecoder.Create(
   ms,
   BitmapCreateOptions.PreservePixelFormat,   // keep pixel format, no cache flags
   BitmapCacheOption.OnLoad                   // fully decode now; no file locks
   );

   BitmapSource src = decoder.Frames[0];
   src.Freeze(); // thread-safe & faster

   // Optional: enforce square, else comment these 3 lines
   // if (src.PixelWidth != src.PixelHeight) return Brushes.Transparent;

   return new ImageBrush(src)
   {
   Stretch = t.Fit switch
   {
   TextureFit.Cover => Stretch.UniformToFill, // crop edges, no distortion
   TextureFit.Contain => Stretch.Uniform,       // show whole image, letterbox
   TextureFit.Stretch => Stretch.Fill,          // fill square, may distort
   _ => Stretch.UniformToFill
   },
   AlignmentX = AlignmentX.Center,
   AlignmentY = AlignmentY.Center
   };
   }
   }
   catch (Exception ex)
   {
   MessageBox.Show($"Texture load failed:\n{ex}", "Texture Error",
   MessageBoxButton.OK, MessageBoxImage.Warning);
   }

   return Brushes.Transparent;
 
 }
  
 private void CreateOrUpdateLabel(FrameworkElement fe, Token t, bool onlyIfExists = false)
 {
   if (TokenLayer == null) return;
   TextBlock? label = t._labelElement;
   if (onlyIfExists && label == null) return;
   if (label == null)
   {
   label = new TextBlock { FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
   t._labelElement = label;
   TokenLayer.Children.Add(label);
   }
   label.Text = t.Label ?? string.Empty;
   var color = IsTokenSelected(t) ? Colors.White : GetFactionColor(t.Faction);
   label.Foreground = new SolidColorBrush(color);
   double x = t.X + (t.SizeCells * _cellSize) / 2.0;
   double y = t.Y + (t.SizeCells * _cellSize) / 2.0;
   Canvas.SetLeft(label, x - (label.ActualWidth / 2));
   Canvas.SetTop(label, y - 12);
   label.Loaded += (_, __) => { Canvas.SetLeft(label, x - (label.ActualWidth / 2)); };
 }
 
 private Color GetFactionColor(Faction f) => f switch {
   Faction.Player => Colors.LimeGreen,
   Faction.Ally => Colors.DodgerBlue,
   Faction.Foe => Colors.OrangeRed,
   Faction.NPC => Colors.Gold,
   Faction.Prop => Color.FromRgb(139, 69, 19), // brown
   _ => Colors.White
 };

 private void SelectToken(FrameworkElement fe, Token t) {
   _selectedElt = fe; _selectedToken = t; SelectionLayer.Children.Clear();
   UpdateSelectionVisuals();
   UpdateSelectedInfoText();
 }

 private void ClearTokenSelection() {
   _selectedElt = null; _selectedToken = null; UpdateSelectionVisuals();
 }

 private bool IsTokenSelected(Token t) => _selectedToken == t;
 
 private void UpdateSelectionVisuals()
 {
   if (TokenLayer == null) return;
   foreach (var rect in TokenLayer.Children.OfType<Rectangle>())
   {
   if (rect.Tag is Token t)
   {
   var strokeColor = IsTokenSelected(t) ? Colors.White : GetFactionColor(t.Faction);
   rect.Stroke = new SolidColorBrush(strokeColor);
   }
   }
   foreach (var t in _tokens)
   {
   if (t._labelElement != null)
   {
   var col = IsTokenSelected(t) ? Colors.White : GetFactionColor(t.Faction);
   t._labelElement.Foreground = new SolidColorBrush(col);
   }
   }
 }
 
 private void UpdateSelectedInfoText() {
   if (_selectedToken is Token t) {
   int col = (int)Math.Round((t.X-_offsetX) / _cellSize);
   int row = (int)Math.Round((t.Y-_offsetY) / _cellSize);
   string who = t.Kind==TokenKind.Unit ? $"Unit {t.Faction}" : "Prop";
   string alt = t.Altitude.HasValue ? $", alt {t.Altitude}" : string.Empty;
   SelectedInfoText.Text = $"{who} at ({col}, {row}){alt}";
   } else {
   SelectedInfoText.Text = "";
   }
 }

 private void ShowContextMenuForToken(FrameworkElement elt, Token t,
 MouseButtonEventArgs e) {
   var menu = new ContextMenu();
   // Faction (units only)
   if (t.Kind == TokenKind.Unit) {
   var faction = new MenuItem { Header = "Set Faction Color" };
   faction.Items.Add(MakeFactionItem("Player (green)", Faction.Player, t));
   faction.Items.Add(MakeFactionItem("Ally (blue)", Faction.Ally, t));
   faction.Items.Add(MakeFactionItem("Foe (red)", Faction.Foe, t));
   faction.Items.Add(MakeFactionItem("NPC (yellow)", Faction.NPC, t));
   menu.Items.Add(faction);
   }
   // Label
   var label = new MenuItem { Header = "Add / Edit Label" };
   label.Click += (_, __) => {
   var input = Microsoft.VisualBasic.Interaction.InputBox("Enter label (leave blank to clear):", "Token Label", t.Label ?? "");
   t.Label = string.IsNullOrWhiteSpace(input) ? null : input;
   CreateOrUpdateLabel(elt, t);
   UpdateSelectionVisuals();
   };
   menu.Items.Add(label);
   // Texture
   var texture = new MenuItem { Header = "Select Texture (square)" };
   texture.Click += (_, __) =>
   {
   var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp" };
   if (dlg.ShowDialog() == true)
   {
   // Enforce square only for Units
   if (t.Kind == TokenKind.Unit && !IsSquareImage(dlg.FileName, out var w, out var h))
   {
   MessageBox.Show($"Texture must be square. Got {w}×{h}.", "Invalid texture",
     MessageBoxButton.OK, MessageBoxImage.Warning);
   return;
   }
   t.TexturePath = dlg.FileName;
   ApplyTokenVisual(elt, t);
   }
   };
   menu.Items.Add(texture);
   // Texture fit
   if (t.Kind == TokenKind.Prop)
   {
   var fitMenu = new MenuItem { Header = "Texture Fit" };
   void FitItem(string label, TextureFit fit)
   {
   var mi = new MenuItem { Header = label, IsCheckable = true, IsChecked = t.Fit == fit };
   mi.Click += (_, __) => { t.Fit = fit; ApplyTokenVisual(elt, t); };
   fitMenu.Items.Add(mi);
   }
   // You can show this for both, or only for props:
   FitItem("Cover (crop, no distortion)", TextureFit.Cover);
   FitItem("Contain (letterbox)", TextureFit.Contain);
   FitItem("Stretch (may distort)", TextureFit.Stretch);
   menu.Items.Add(fitMenu);
   }
   // Resize in cells
   var resize = new MenuItem { Header = "Resize (grid tiles)" };
   foreach (var n in new[] {1,2,3,4,5}) {
   var it = new MenuItem { Header = $"{n} x {n}", IsCheckable = true, IsChecked = t.SizeCells==n };
   it.Click += (_, __) => { t.SizeCells = n; ApplyTokenVisual(elt, t); };
   resize.Items.Add(it);
   }
   menu.Items.Add(resize);
   // Altitude (units only)
   if (t.Kind == TokenKind.Unit) {
   var alt = new MenuItem { Header = "Set Altitude" };
   alt.Click += (_, __) => {
   var input = Microsoft.VisualBasic.Interaction.InputBox("Enter altitude (integer, + up / - down):", "Altitude", t.Altitude?.ToString() ?? "0");
   if (int.TryParse(input, out var val)) { t.Altitude = val;
   UpdateSelectedInfoText(); }
   else MessageBox.Show("Altitude must be an integer.");
   };
   menu.Items.Add(alt);
   }
   menu.Items.Add(new Separator());
   var delete = new MenuItem { Header = "Delete" };
   delete.Click += (_, __) => { RemoveToken(elt, t); };
   menu.Items.Add(delete);
   elt.ContextMenu = menu;
   menu.IsOpen = true;
 }

 private MenuItem MakeFactionItem(string header, Faction f, Token t) {
   var mi = new MenuItem { Header = header, IsCheckable = true, IsChecked = t.Faction==f };
   mi.Click += (_, __) => {
   if (f == Faction.Player && _tokens.Any(x => x != t &&
   x.Kind==TokenKind.Unit && x.Faction==Faction.Player)) {
   MessageBox.Show("Only one green player unit is allowed.", "Rule",
   MessageBoxButton.OK, MessageBoxImage.Information);
   return;
   }
   t.Faction = f; ApplyTokenVisual((FrameworkElement)_selectedElt!, t);
   UpdateSelectionVisuals(); UpdateSelectedInfoText();
   };
   return mi;
 }
 
 private void RemoveToken(FrameworkElement elt, Token t)
 {
   if (TokenLayer == null) return;
   TokenLayer.Children.Remove(elt);
   if (t._labelElement != null) TokenLayer.Children.Remove(t._labelElement);
   _tokens.Remove(t);
   if (_selectedToken == t) ClearTokenSelection();
 }
 
 // ================= DICE ROLLER =================
 private void OnPickDie(object? s, RoutedEventArgs e) {
   var dlg = new DicePickerWindow { Owner = this };
   if (dlg.ShowDialog() == true) {
   _dieSides = dlg.SelectedSides;
   PickDieButton.Content = $"Pick Die (d{_dieSides})";
   PickedDieLabel.Text = $"d{_dieSides}";
   }
 }

 private void OnRollDice(object? s, RoutedEventArgs e) {
   if (!int.TryParse(DiceCountBox.Text, out var count) || count <= 0) {
   MessageBox.Show("Enter a positive integer for the number of dice.",
   "Invalid input", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
   if (!int.TryParse(ModifierBox.Text, out var mod)) {
   MessageBox.Show("Modifier must be an integer (e.g., -2, 0, 5).",
   "Invalid input", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
   if (_dieSides <= 0) { MessageBox.Show("Pick a valid die (d4, d6, ...).",
   "Invalid die", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
   var rolls = RollMany(count, _dieSides); var sum = rolls.Sum() + mod;
   ResultBox.Text = $"{sum}   (rolls: {string.Join(", ", rolls)}; modifier {mod:+#;-#;0})";
 }

 private static int RollDie(int sides) => RandomNumberGenerator.GetInt32(1,
 sides + 1);
 
 private static int[] RollMany(int count, int sides) { var arr = new
 int[count]; for (int i = 0; i < count; i++) arr[i] = RollDie(sides); return
 arr; }
 
 // ================= SAVE / LOAD =================
 private void OnSaveState(object? s, RoutedEventArgs e) {
   var dlg = new SaveFileDialog { Filter = "Tabletop Map Save|*.json", FileName = "map-save.json" };
   if (dlg.ShowDialog() != true) return;
   var state = new SaveState {
   ImagePath = (MapImage.Source as BitmapImage)?.UriSource?.LocalPath,
   CellSize = _cellSize, OffsetX = _offsetX, OffsetY = _offsetY,
   Tokens = _tokens.Select(t => SaveToken.FromToken(t)).ToList()
   };
   var opts = new JsonSerializerOptions { WriteIndented = true };
   File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(state, opts));
 }

 private void OnLoadState(object? s, RoutedEventArgs e) {
   var dlg = new OpenFileDialog { Filter = "Tabletop Map Save|*.json" };
   if (dlg.ShowDialog() != true) return;
   try {
   var txt = File.ReadAllText(dlg.FileName);
   var state = JsonSerializer.Deserialize<SaveState>(txt);
   if (state == null) { MessageBox.Show("Invalid save file."); return; }
   // Image
   if (!string.IsNullOrEmpty(state.ImagePath) &&
   File.Exists(state.ImagePath)) {
   MapImage.Source = new BitmapImage(new Uri(state.ImagePath));
   } else {
   MapImage.Source = null; // allow missing map
   }
   // Grid
   _cellSize = state.CellSize; _offsetX = state.OffsetX; _offsetY = state.OffsetY;
   CellSizeBox.Text = _cellSize.ToString(); OffsetXBox.Text = _offsetX.ToString(); OffsetYBox.Text = _offsetY.ToString();
   if (MapImage.Source is BitmapSource bmp2)
   {
   World.Width = bmp2.PixelWidth;
   World.Height = bmp2.PixelHeight;
   }
   RedrawGrid();
   // Tokens
   TokenLayer.Children.Clear(); SelectionLayer.Children.Clear();
   _tokens.Clear();
   if (state.Tokens != null) {
   foreach (var st in state.Tokens) { var t = st.ToToken();
   AddTokenVisual(t); }
   }
   ClearTokenSelection();
   } catch (Exception ex) { MessageBox.Show($"Failed to load: {ex.Message}"); }
 }

 private void OnCenterPlayer(object? s, RoutedEventArgs e) {
   var player = _tokens.FirstOrDefault(t => t.Kind==TokenKind.Unit &&
   t.Faction==Faction.Player);
   if (player == null) { MessageBox.Show("No player unit on map."); return; }
   // center player's token in view by adjusting Pan (keep current zoom)
   double viewW = ((FrameworkElement)Content).RenderSize.Width;
   double viewH = ((FrameworkElement)Content).RenderSize.Height-120; // approx toolbar+dice height
   double tokenCenterX = player.X + (player.SizeCells * _cellSize)/2.0;
   double tokenCenterY = player.Y + (player.SizeCells * _cellSize)/2.0;
   Pan.X = viewW/2.0-Zoom.ScaleX * tokenCenterX;
   Pan.Y = viewH/2.0-Zoom.ScaleY * tokenCenterY;
 }

 // ================= DATA TYPES =================
 private enum TextureFit { Cover, Contain, Stretch }
 private record Token {
   public TokenKind Kind { get; set; }
   public Faction Faction { get; set; }
   public double X { get; set; }
   public double Y { get; set; }
   public int SizeCells { get; set; } = 1; // 1..5
   public string? Label { get; set; }
   public string? TexturePath { get; set; }
   public int? Altitude { get; set; } // units only
                                    // runtime-only
   public TextureFit Fit { get; set; } = TextureFit.Cover; // default
   [JsonIgnore] public TextBlock? _labelElement { get; set; }
 }
 private enum TokenKind { Unit, Prop }
 
 // ======== SAVE STRUCTS ========
 private class SaveState {
   public string? ImagePath { get; set; }
 
   public double CellSize { get; set; }
   public double OffsetX { get; set; }
   public double OffsetY { get; set; }
   public List<SaveToken>? Tokens { get; set; }
 }
 private class SaveToken {
   public string Kind { get; set; } = "Unit";
   public string Faction { get; set; } = "Foe";
   public double X { get; set; }
   public double Y { get; set; }
   public int SizeCells { get; set; }
   public string? Label { get; set; }
   public string? TexturePath { get; set; }
   public int? Altitude { get; set; }

   public string? Fit { get; set; } // store as string
   public static SaveToken FromToken(Token t) => new SaveToken {
   Kind = t.Kind.ToString(), Faction = t.Faction.ToString(), X = t.X, Y = t.Y,
   SizeCells = t.SizeCells, Label = t.Label, TexturePath = t.TexturePath, Altitude = t.Altitude, Fit = t.Fit.ToString()
   };
   public Token ToToken() => new Token {
   Kind = Enum.TryParse<TokenKind>(Kind, out var k) ? k : TokenKind.Unit,
   Faction = Enum.TryParse<TabletopMap.Faction>(this.Faction, out var f) ? f : TabletopMap.Faction.Foe,
   X = X, Y = Y, SizeCells = Math.Clamp(SizeCells,1,5), Label = Label, TexturePath = TexturePath, Altitude = Altitude, Fit = Enum.TryParse<TextureFit>(Fit, out var fm) ? fm : TextureFit.Cover
   };
   }
 }
 }

namespace TabletopMap
{
    public enum Faction
    {
        Player,
        Ally,
        Foe,
        NPC,
        Prop
    }
}