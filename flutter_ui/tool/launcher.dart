// Run from flutter_ui with flutter test tool/launcher.dart.
// Android 7/8 installers that do not interpret adaptive icons read these bitmaps.
import 'dart:io';
import 'dart:ui';
import 'package:alh_mobile/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test(
    'render legacy icons at the original size with an optical baseline',
    () async {
      const sizes = {
        'mdpi': 48,
        'hdpi': 72,
        'xhdpi': 96,
        'xxhdpi': 144,
        'xxxhdpi': 192,
      };
      for (final e in sizes.entries) {
        final n = e.value;
        for (final round in [false, true]) {
          final rec = PictureRecorder();
          final canvas = Canvas(rec)..scale(n / 128);
          final black = Paint()..color = const Color(0xff000000);
          if (round) {
            canvas.drawCircle(const Offset(64, 64), 64, black);
          } else {
            canvas.drawRect(const Rect.fromLTWH(0, 0, 128, 128), black);
          }
          canvas.translate(64, 66);
          canvas.scale(1.23);
          canvas.translate(-64, -64);
          canvas.drawPath(
            BrandMark.letters(),
            Paint()..color = const Color(0xffffffff),
          );
          final picture = rec.endRecording();
          final image = await picture.toImage(n, n);
          final png = await image.toByteData(format: ImageByteFormat.png);
          final dir =
              '../ALHProMobile/Resources/AppIcon/legacy/mipmap-' + e.key;
          final suffix = round ? '_round' : '';
          await File(
            '$dir/appicon$suffix.png',
          ).writeAsBytes(png!.buffer.asUint8List());
          image.dispose();
          picture.dispose();
        }
      }
    },
  );
}
