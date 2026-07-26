using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

class Program {
  [STAThread] static void Main() {
    var run = new Run("Qty");
    try {
      VisualTreeHelper.GetParent(run);
      Console.WriteLine("GetParent(Run) OK");
    } catch (Exception ex) {
      Console.WriteLine("GetParent(Run) THROWS: " + ex.GetType().Name + ": " + ex.Message);
    }
    try {
      var p = LogicalTreeHelper.GetParent(run);
      Console.WriteLine("LogicalTreeHelper parent: " + (p?.GetType().Name ?? "null"));
    } catch (Exception ex) {
      Console.WriteLine("Logical THROWS: " + ex.Message);
    }
  }
}
