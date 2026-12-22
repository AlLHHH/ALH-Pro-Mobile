package com.alhhh.alhpro;

import android.app.Activity;
import android.content.Context;
import android.content.ContentResolver;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Matrix;
import android.media.ExifInterface;
import android.media.MediaMetadataRetriever;
import android.net.Uri;
import android.os.Build;
import android.util.LruCache;
import android.util.Size;
import io.flutter.plugin.common.MethodChannel;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.util.Map;
import java.util.concurrent.Executors;
import java.util.concurrent.ExecutorService;

// Never decode a full-size image in Flutter's UI isolate or hold up the job bridge.
final class ThumbnailLoader {
    private static final int EDGE = 160;
    private static final ExecutorService queue = Executors.newFixedThreadPool(2);
    private static final LruCache<String,byte[]> cache = new LruCache<String,byte[]>(2 << 20) {
        @Override protected int sizeOf(String k, byte[] value) { return value.length; }
    };

    static void load(Activity activity, Map<?, ?> args, MethodChannel.Result reply) {
        String key = String.valueOf(args.get("uri"));
        Uri uri = Uri.parse(key);
        if (!ContentResolver.SCHEME_CONTENT.equals(uri.getScheme())) { reply.success(null); return; }
        boolean photo = Boolean.TRUE.equals(args.get("photo"));
        Context context = activity.getApplicationContext();
        queue.execute(new Runnable() { public void run() {
            if (activity.isDestroyed()) return;
            byte[] bytes = cache.get(key);
            if (bytes == null) {
                Bitmap image = null;
                try {
                    if (Build.VERSION.SDK_INT >= 29) {
                        try { image = context.getContentResolver().loadThumbnail(uri, new Size(EDGE,EDGE), null); }
                        catch (Exception unavailable) { /* Other document providers may not supply previews. */ }
                    }
                    if (image == null) image = photo ? decode(context.getContentResolver(),uri) : frame(context,uri);
                    if (image != null) {
                        int width = image.getWidth(), height = image.getHeight();
                        double factor = (double)EDGE / Math.max(width,height);
                        if (factor < 1) {
                            Bitmap scaled = Bitmap.createScaledBitmap(image,Math.max(1,(int)Math.round(width*factor)),
                                Math.max(1,(int)Math.round(height*factor)),true);
                            if (image != scaled) image.recycle();
                            image = scaled;
                        }
                        ByteArrayOutputStream out = new ByteArrayOutputStream();
                        if (image.compress(Bitmap.CompressFormat.PNG,100,out)) {
                            bytes = out.toByteArray();
                            cache.put(key,bytes);
                        }
                    }
                } catch (Exception | OutOfMemoryError unavailable) {
                    // A bad thumbnail must never prevent removing or processing the source.
                } finally {
                    if (image != null) image.recycle();
                }
            }
            byte[] result = bytes;
            activity.runOnUiThread(new Runnable() { public void run() { if (!activity.isDestroyed()) reply.success(result); }});
        }});
    }

    private static Bitmap frame(Context ctx, Uri uri) throws Exception {
        MediaMetadataRetriever reader = new MediaMetadataRetriever();
        try {
            reader.setDataSource(ctx,uri);
            if (Build.VERSION.SDK_INT >= 27)
                return reader.getScaledFrameAtTime(-1, MediaMetadataRetriever.OPTION_CLOSEST_SYNC, EDGE,EDGE);
            long w = Long.parseLong(reader.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_WIDTH));
            long h = Long.parseLong(reader.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_HEIGHT));
            return w*h <= 4096L*2160 ? reader.getFrameAtTime() : null;
        } finally { reader.release(); }
    }

    private static Bitmap decode(ContentResolver resolver, Uri uri) throws Exception {
        BitmapFactory.Options opts = new BitmapFactory.Options();
        opts.inJustDecodeBounds = true;
        try (InputStream in = resolver.openInputStream(uri)) { BitmapFactory.decodeStream(in,null,opts); }
        if (opts.outHeight <= 0 || opts.outWidth <= 0) return null;
        opts.inSampleSize = 1;
        while (Math.max(opts.outWidth,opts.outHeight)/opts.inSampleSize >= 2*EDGE) opts.inSampleSize *= 2;
        opts.inJustDecodeBounds = false;
        Bitmap bitmap;
        try (InputStream in = resolver.openInputStream(uri)) { bitmap = BitmapFactory.decodeStream(in,null,opts); }
        if (bitmap == null) return null;
        try (InputStream in = resolver.openInputStream(uri)) {
            int orientation = new ExifInterface(in).getAttributeInt(ExifInterface.TAG_ORIENTATION,1);
            Matrix m = new Matrix();
            switch (orientation) {
                case 2: m.setScale(-1,1); break;
                case 3: m.setRotate(180); break;
                case 4: m.setScale(1,-1); break;
                case 5: m.setRotate(90); m.postScale(-1,1); break;
                case 6: m.setRotate(90); break;
                case 7: m.setRotate(270); m.postScale(-1,1); break;
                case 8: m.setRotate(270); break;
                default: return bitmap;
            }
            Bitmap rotated = Bitmap.createBitmap(bitmap,0,0,bitmap.getWidth(),bitmap.getHeight(),m,true);
            if (rotated != bitmap) bitmap.recycle();
            bitmap = rotated;
        } catch (Exception ignored) {}
        return bitmap;
    }
}
