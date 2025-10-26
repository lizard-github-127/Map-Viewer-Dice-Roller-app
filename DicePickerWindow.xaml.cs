 using System.Windows;
 namespace TabletopMap {
 public partial class DicePickerWindow : Window {
 public int SelectedSides { get; private set; } = 20;
 public DicePickerWindow() { InitializeComponent(); }
 private void OnPick(object sender, RoutedEventArgs e) {
   if (sender is FrameworkElement fe && fe is System.Windows.Controls.Button
   b) {
   var txt = (string)b.Content; // e.g., "d20"
   if (txt.StartsWith("d") && int.TryParse(txt[1..], out var sides)) {
   SelectedSides = sides;
   DialogResult = true;
   Close();
 }
 }
 }
 }
 }