using SimpleExcelViewer.Mvvm;
using System.Windows.Media;

namespace SimpleExcelViewer.ViewModels;

public class ColorEditItem : BindableBase {
	public byte R {
		get => GetValue<byte>();
		set {
			if (SetValue(value)) {
				RaisePropertyChanged(nameof(Color));
			}
		}
	}

	public byte G {
		get => GetValue<byte>();
		set {
			if (SetValue(value)) {
				RaisePropertyChanged(nameof(Color));
			}
		}
	}

	public byte B {
		get => GetValue<byte>();
		set {
			if (SetValue(value)) {
				RaisePropertyChanged(nameof(Color));
			}
		}
	}

	public Color Color {
		get => new() { R = R, G = G, B = B, A = 255 };
		set {
			R = value.R;
			G = value.G;
			B = value.B;
			RaisePropertyChanged(nameof(Color));
		}
	}
}
