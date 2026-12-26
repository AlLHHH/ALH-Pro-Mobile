/// Logical pixels shared by the Flutter dock and Android's symbol mask.
abstract final class DockMetrics {
  static const height = 56.0;
  static const inset = 4.0;
  static const lensHeight = height - 2 * inset;
  static const lift = 12.0;
  static const iconSize = 24.0;
  static const iconY = -8.0;
  static const labelY = 12.0;
  static const fontSize = 11.5;
  static const symbolLift = .12;
  static const bottom = 12.0;
  static const margin = 22.0;
  static const maxWidth = 380.0;

  static double trayScale(double width, double depth) =>
      1 + 8 * depth / width.clamp(160.0, double.infinity);
}
