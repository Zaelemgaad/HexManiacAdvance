using HavenSoft.HexManiac.Core.Models;
using System;
using System.Threading.Tasks;

namespace HavenSoft.HexManiac.Core.ViewModels.QuickEditItems {
   public class SetSimpleUiMode : IQuickEditItem {
      private readonly EditorViewModel editor;
      private readonly bool enabled;

      public string Name => enabled ? "Enable Simple UI" : "Disable Simple UI";

      public string Description => enabled
         ? "Turns on a lighter, less cluttered HMA layout by enabling Spartan Mode behind the scenes."
         : "Turns off Simple UI and restores the full HMA layout.";

      public string WikiLink => string.Empty;

      public event EventHandler CanRunChanged;

      public SetSimpleUiMode(EditorViewModel editor, bool enabled) {
         this.editor = editor;
         this.enabled = enabled;
         editor.PropertyChanged += (sender, e) => {
            if (e.PropertyName == nameof(EditorViewModel.SpartanMode)) CanRunChanged?.Invoke(this, EventArgs.Empty);
         };
      }

      public bool CanRun(IViewPort viewPort) => editor.SpartanMode != enabled;

      public Task<ErrorInfo> Run(IViewPort viewPort) {
         editor.SpartanMode = enabled;
         if (viewPort is IRaiseMessageTab tab) {
            tab.RaiseMessage(enabled
               ? "Simple UI enabled. This uses HMA's Spartan Mode to reduce clutter."
               : "Simple UI disabled. Full HMA layout restored.");
         }
         CanRunChanged?.Invoke(this, EventArgs.Empty);
         return Task.FromResult(ErrorInfo.NoError);
      }

      public void TabChanged() => CanRunChanged?.Invoke(this, EventArgs.Empty);
   }
}
