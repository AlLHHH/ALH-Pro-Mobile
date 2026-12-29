package com.alhhh.alhpro;

import android.graphics.*;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.util.Log;
import android.view.Surface;
import com.kyant.backdrop.RuntimeShaderCacheImpl;
import com.kyant.backdrop.RuntimeShaderKt;
import com.kyant.backdrop.internal.ShadersKt;
import io.flutter.embedding.engine.FlutterEngine;
import io.flutter.plugin.common.MethodCall;
import io.flutter.plugin.common.MethodChannel;
import io.flutter.view.TextureRegistry;
import java.nio.ByteBuffer;
import java.util.HashMap;
import java.util.Map;

// Android 13+. Flutter owns layout and input. Backdrop's original AGSL runs on
// Android's GPU canvas, on a separate transparent texture below Flutter dialogs.
@android.annotation.TargetApi(33)
final class KyantDock implements MethodChannel.MethodCallHandler {
    private static final String TAG = "ALHKyant";
    private final MethodChannel channel;
    private final TextureRegistry registry;
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final Map<Long, Session> sessions = new HashMap<>();

    KyantDock(FlutterEngine engine) {
        registry = engine.getRenderer();
        channel = new MethodChannel(engine.getDartExecutor().getBinaryMessenger(), "alh/kyant");
        channel.setMethodCallHandler(this);
    }

    @Override public void onMethodCall(MethodCall call, MethodChannel.Result reply) {
        try {
            if ("open".equals(call.method)) {
                int w = call.argument("width"), h = call.argument("height");
                if (w < 32 || h < 32 || w > 4096 || h > 1024) {
                    throw new IllegalArgumentException("Invalid dock size");
                }
                Session session = new Session(registry, w, h);
                long id = session.output.id();
                sessions.put(id, session);
                reply.success(id);
                return;
            }
            long id = ((Number) call.argument("id")).longValue();
            Session session = sessions.get(id);
            if ("close".equals(call.method)) {
                if (session != null) sessions.remove(id).close();
                reply.success(null);
            } else if ("frame".equals(call.method)) {
                if (session == null) reply.error("closed", "Texture closed", null);
                else session.frame(call, reply);
            } else reply.notImplemented();
        } catch (RuntimeException | LinkageError | OutOfMemoryError error) {
            Log.w(TAG, "Unable to initialize Backdrop", error);
            reply.error("kyant", error.toString(), null);
        }
    }

    void dispose() {
        channel.setMethodCallHandler(null);
        for (Session s : sessions.values()) s.close();
        sessions.clear();
    }

    private final class Session implements TextureRegistry.SurfaceProducer.Callback {
        final TextureRegistry.SurfaceProducer output;
        final HandlerThread thread = new HandlerThread("ALH-Backdrop");
        final Handler render;
        final int width, height;
        private Layers layers;
        private volatile boolean closed, available = true;

        Session(TextureRegistry registry, int w, int h) {
            width = w;
            height = h;
            output = registry.createSurfaceProducer();
            try {
                output.setSize(w, h);
                output.setCallback(this);
                thread.start();
                render = new Handler(thread.getLooper());
            } catch (RuntimeException | LinkageError | OutOfMemoryError error) {
                if (thread.isAlive()) thread.quitSafely();
                output.release();
                throw error;
            }
        }

        @Override public void onSurfaceCleanup() { available = false; }
        @Override public void onSurfaceAvailable() {
            available = true;
            if (closed) return;
            // Ask Flutter for the current page and pose after a surface loss.
            channel.invokeMethod("refresh", output.id());
        }

        void frame(MethodCall call, MethodChannel.Result reply) {
            if (!available) {
                reply.success(false);
                return;
            }
            Surface surface = output.getSurface();
            render.post(new Runnable() { @Override public void run() {
                try {
                    if (!closed && available && surface.isValid()) {
                        if (layers == null) layers = new Layers(width, height, Layers.number(call, "scaleY"));
                        layers.update(call);
                        Canvas canvas = surface.lockHardwareCanvas();
                        try {
                            canvas.drawColor(Color.TRANSPARENT, PorterDuff.Mode.CLEAR);
                            layers.paint(canvas, call);
                        } finally {
                            surface.unlockCanvasAndPost(canvas);
                        }
                        complete(reply, true, null);
                    } else complete(reply, false, null);
                } catch (RuntimeException | LinkageError | OutOfMemoryError error) {
                    Log.w(TAG, "Backdrop frame failed", error);
                    complete(reply, false, error);
                }
            }});
        }

        private void complete(MethodChannel.Result reply, boolean drawn, Throwable error) {
            ui.post(new Runnable() { @Override public void run() {
                if (error != null && available && !closed) reply.error("draw", error.toString(), null);
                else reply.success(drawn);
            }});
        }

        void close() {
            if (closed) return;
            closed = true;
            output.setCallback(null);
            // Never release the producer while the render thread still owns a canvas.
            render.post(new Runnable() { @Override public void run() {
                try {
                    if (layers != null) layers.release();
                } catch (RuntimeException | LinkageError error) {
                    Log.w(TAG, "Backdrop cleanup failed", error);
                } finally {
                    layers = null;
                    ui.post(new Runnable() { @Override public void run() {
                        try { output.release(); }
                        catch (RuntimeException | LinkageError error) {
                            Log.w(TAG, "Backdrop surface already detached", error);
                        }
                    }});
                    thread.quitSafely();
                }
            }});
        }
    }

    private static final class Layers {
        private final RuntimeShaderCacheImpl cache = new RuntimeShaderCacheImpl();
        private final com.kyant.backdrop.RuntimeShader trayLens = cache.obtainRuntimeShader(
                "Refraction", ShadersKt.RoundedRectRefractionShaderString);
        private final com.kyant.backdrop.RuntimeShader selectionLens = cache.obtainRuntimeShader(
                "RefractionWithDispersion", ShadersKt.getRoundedRectRefractionWithDispersionShaderString());
        private final com.kyant.backdrop.RuntimeShader highlight = cache.obtainRuntimeShader(
                "Default", ShadersKt.DefaultHighlightShaderString);
        private final RenderNode backdrop = new RenderNode("Kyant backdrop");
        private final RenderNode tray = new RenderNode("Kyant tray");
        private final RenderNode lens = new RenderNode("Kyant selection");
        // A single feathered distance field spans both sides of the rim. A
        // translucent setShadowLayer color ignores the changing paint alpha.
        // Keep the penumbra inside the texture, including at the edge slots.
        private final RuntimeShader shade = new RuntimeShader(
                "uniform float2 center; uniform float2 halfBox; uniform float2 unit;\n" +
                "uniform float strength; uniform float textureWidth; uniform float2 radii;\n" +
                "half4 main(float2 pixel) {\n" +
                "  float2 p = (pixel - center) / unit;\n" +
                "  float r = p.x < 0.0 ? radii.x : radii.y;\n" +
                "  float2 edge = max(abs(p) - (halfBox - r), 0.0);\n" +
                "  float d = length(edge) - r;\n" +
                "  float top = smoothstep(-r, r, -p.y);\n" +
                "  float outer = (0.115 - 0.065 * top) * (1.0 - smoothstep(-2.0, 10.0, d));\n" +
                "  float inner = 0.115 * top * smoothstep(-8.0, 1.0, d);\n" +
                "  float amount = mix(inner, outer, smoothstep(-1.0, 1.0, d));\n" +
                "  float margin = min(pixel.x, textureWidth - pixel.x) / unit.x;\n" +
                "  return half4(0.0, 0.0, 0.0, strength * amount * smoothstep(0.0, 5.0, margin));\n" +
                "}");
        private final Paint shadow = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint glow = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint veil = new Paint();
        private final Shader nightVeil, dayVeil;
        private final Paint brush = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
        private final Paint ink = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
        private final RectF base = new RectF(), selection = new RectF(), local = new RectF();
        private final RectF lastLens = new RectF();
        private final PorterDuffColorFilter white = tint(Color.WHITE), black = tint(Color.BLACK);
        private final PorterDuffColorFilter blueLight = tint(0xff0088ff), blueDark = tint(0xff0091ff);
        private final Path shell = new Path(), bubble = new Path();
        private final Path localRim = new Path();
        private final float[] corners = new float[8];
        private final Rect bounds;
        private final float dp;
        private Bitmap page, symbols;
        private boolean first = true, trayDirty = true;
        private float trayPressure = -1, lensPressure = -1, lensBend, lightBend;

        private static PorterDuffColorFilter tint(int color) {
            return new PorterDuffColorFilter(color, PorterDuff.Mode.SRC_IN);
        }

        Layers(int width, int height, float scaleY) {
            bounds = new Rect(0, 0, width, height);
            dp = scaleY;
            shade.setFloatUniform("textureWidth", (float) width);
            shadow.setShader(shade);
            // Blend page contrast down towards the fixed text baseline. Reuse
            // the same gradient in tray coordinates inside the moving lens.
            float mid = height * .5f;
            nightVeil = new LinearGradient(0, mid - 18 * dp, 0, mid + 4 * dp,
                    0xb5121212, 0xe3121212, Shader.TileMode.CLAMP);
            dayVeil = new LinearGradient(0, mid - 18 * dp, 0, mid + 4 * dp,
                    0xb5fafafa, 0xe3fafafa, Shader.TileMode.CLAMP);
            // The gradient is fixed in lens space. Only its pose and opacity change.
            glow.setShader(new RadialGradient(0, 0, 1, Color.WHITE, 0x00ffffff, Shader.TileMode.CLAMP));
            highlight.setFloatUniform("angle", (float) (Math.PI / 4));
            highlight.setFloatUniform("falloff", 1f);
            RuntimeShaderKt.asAndroidRuntimeShader(highlight).setColorUniform("color", Color.WHITE);
            for (RenderNode node : new RenderNode[]{backdrop, tray}) {
                node.setPosition(0, 0, width, height);
            }
            ColorMatrix vibrancy = new ColorMatrix();
            vibrancy.setSaturation(1.5f);
            RenderEffect color = RenderEffect.createColorFilterEffect(new ColorMatrixColorFilter(vibrancy));
            backdrop.setRenderEffect(RenderEffect.createBlurEffect(8 * dp, 8 * dp, color, Shader.TileMode.CLAMP));
        }

        static Bitmap write(Bitmap previous, int width, int height, byte[] rgba) {
            if (width <= 0 || height <= 0 || (long) width * height * 4 != rgba.length) {
                throw new IllegalArgumentException("Invalid RGBA frame");
            }
            if (previous == null || previous.getWidth() != width || previous.getHeight() != height) {
                previous = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
            }
            previous.copyPixelsFromBuffer(ByteBuffer.wrap(rgba));
            return previous;
        }

        void update(MethodCall call) {
            byte[] pixels = call.argument("page");
            if (pixels != null) {
                trayDirty = true;
                page = write(page, call.argument("pageWidth"), call.argument("pageHeight"), pixels);
                Canvas source = backdrop.beginRecording();
                try { source.drawBitmap(page, null, bounds, brush); }
                finally { backdrop.endRecording(); }
            }
            byte[] mask = call.argument("symbols");
            if (mask != null) symbols = write(symbols, bounds.width(), bounds.height(), mask);
            if (symbols == null || page == null) throw new IllegalStateException("Missing dock layers");
        }

        // Kyant orders the corner radii clockwise from the top left.
        private void setCorners(com.kyant.backdrop.RuntimeShader shader, RectF box, boolean moving) {
            float r = Math.min(box.width(), box.height()) * .5f;
            float left = moving ? corners[0] : r, right = moving ? corners[2] : r;
            shader.setFloatUniform("size", box.width(), box.height());
            shader.setFloatUniform("cornerRadii", left, right, right, left);
        }

        // Backdrop Lens.kt uses a negative refraction amount. The offset is
        // relative to the RenderNode recording this lens.
        private RenderEffect effect(com.kyant.backdrop.RuntimeShader shader, RectF box,
                                    float height, float amount, boolean dispersion) {
            setCorners(shader, box, shader == selectionLens);
            shader.setFloatUniform("offset", -box.left, -box.top);
            shader.setFloatUniform("refractionHeight", height * dp);
            shader.setFloatUniform("refractionAmount", -amount * dp);
            shader.setFloatUniform("depthEffect", 0f);
            if (dispersion) shader.setFloatUniform("chromaticAberration", 1f);
            return RenderEffect.createRuntimeShaderEffect(RuntimeShaderKt.asAndroidRuntimeShader(shader), "content");
        }

        private void rim(Canvas canvas, RectF box, float opacity, float bend) {
            if (opacity <= 0) return;
            setCorners(highlight, box, box == selection);
            if (lightBend != bend) {
                highlight.setFloatUniform("angle", (float) (Math.PI / 4) + bend * .36f);
                lightBend = bend;
            }
            brush.setShader(RuntimeShaderKt.asAndroidRuntimeShader(highlight));
            // Source-over keeps highlights bounded over bright content.
            brush.setAlpha(Math.round(255 * opacity));
            brush.setStyle(Paint.Style.STROKE);
            brush.setStrokeWidth(Math.max(1, .42f * dp));
            canvas.save();
            canvas.translate(box.left, box.top);
            if (bend != 0f) {
                localRim.set(bubble);
                localRim.offset(-box.left, -box.top);
                canvas.drawPath(localRim, brush);
            } else {
                float r = Math.min(box.width(), box.height()) * .5f;
                canvas.drawRoundRect(0, 0, box.width(), box.height(), r, r, brush);
            }
            canvas.restore();
            brush.setShader(null);
            brush.setStyle(Paint.Style.FILL);
            brush.setColor(Color.WHITE);
        }

        private void row(Canvas canvas, PorterDuffColorFilter filter, float scale, float dpX, int slots) {
            ink.setColorFilter(filter);
            if (scale == 1f) {
                canvas.drawBitmap(symbols, null, bounds, ink);
                return;
            }
            float slot = (bounds.width() - 36 * dpX) / slots;
            // Scaled symbols are recorded only in the cropped lens node.
            // Include its one-pixel border and the floor/ceil rounding margin.
            float reach = slot * .5f * scale + 2;
            for (int i = 0; i < slots; i++) {
                float x = 18 * dpX + (i + .5f) * slot;
                if (x + reach < selection.left || x - reach > selection.right) continue;
                canvas.save();
                canvas.scale(scale, scale, x, bounds.exactCenterY());
                canvas.clipRect(x - slot * .5f, 0, x + slot * .5f, bounds.height());
                canvas.drawBitmap(symbols, null, bounds, ink);
                canvas.restore();
            }
        }

        void paint(Canvas canvas, MethodCall call) {
            if (!canvas.isHardwareAccelerated()) throw new IllegalStateException("No GPU surface");
            final boolean dark = Boolean.TRUE.equals(call.argument("dark"));
            final int slots = (int) number(call, "slots");
            if (slots <= 0 || slots > 12) throw new IllegalArgumentException("Invalid dock slot count");
            final float progress = number(call, "pressure");
            final float bend = number(call, "bend");
            // Width and height round independently at fractional screen densities.
            final float dpX = number(call, "scaleX");
            final float x = (14 + number(call, "x")) * dpX;
            final float y = bounds.exactCenterY();
            final float w = number(call, "w") * dpX, h = number(call, "h") * dp;
            final float scale = number(call, "trayScale");
            base.set(14 * dpX, 14 * dp, bounds.width() - 14 * dpX, bounds.height() - 14 * dp);
            base.inset(-base.width() * .5f * (scale - 1), -base.height() * .5f * (scale - 1));
            selection.set(x - w / 2, y - h / 2, x + w / 2, y + h / 2);
            round(shell, base);
            // Lift the leading shoulder without offsetting the touch centre.
            // Clip, refraction, rim and shadow share the same pair of radii.
            float r = Math.min(w, h) * .5f;
            corners[0] = corners[1] = corners[6] = corners[7] = r * (1f + .18f * Math.min(0f, bend));
            corners[2] = corners[3] = corners[4] = corners[5] = r * (1f - .18f * Math.max(0f, bend));
            bubble.rewind();
            bubble.addRoundRect(selection, corners, Path.Direction.CW);
            veil.setShader(dark ? nightVeil : dayVeil);
            // Rerecord a new page independently of the tray's optical geometry.
            // The runtime effect only depends on pressure and texture dimensions.
            if (trayDirty || !tray.hasDisplayList()) {
                Canvas body = tray.beginRecording();
                try { body.drawRenderNode(backdrop); }
                finally { tray.endRecording(); }
                trayDirty = false;
            }
            if (trayPressure != progress) {
                tray.setRenderEffect(effect(trayLens, base, 24, 24, false));
                trayPressure = progress;
            }
            canvas.save();
            canvas.clipPath(shell);
            canvas.drawRenderNode(tray);
            canvas.drawPaint(veil);
            canvas.clipOutPath(bubble);
            row(canvas, dark ? white : black, 1, dpX, slots);
            canvas.restore();
            canvas.save();
            canvas.clipOutPath(bubble);
            float lift = progress * progress * (3f - 2f * progress);
            rim(canvas, base, (dark ? .17f : .28f) * (1f - .26f * lift), 0);
            canvas.restore();

            PorterDuffColorFilter accent = dark ? blueDark : blueLight;
            canvas.save();
            canvas.clipPath(bubble);
            // Fade the refracted texture onto the actual resting glyphs while
            // there is still subpixel motion. No last-frame layer substitution.
            float blend = Math.min(1f, progress / .25f);
            blend = blend * blend * (3f - 2f * blend);
            if (blend < 1f) row(canvas, accent, 1, dpX, slots);
            if (blend > .001f) {
                // The seven-sample dispersion pass runs only inside the moving
                // selection. Retain a 1px margin for subpixel placement.
                int left = (int) Math.floor(selection.left) - 1;
                int top = (int) Math.floor(selection.top) - 1;
                int right = (int) Math.ceil(selection.right) + 1;
                int bottom = (int) Math.ceil(selection.bottom) + 1;
                local.set(selection);
                local.offset(-left, -top);
                lens.setPosition(left, top, right, bottom);
                Canvas contents = lens.beginRecording();
                try {
                    contents.translate(-left, -top);
                    contents.drawRenderNode(tray);
                    contents.drawPaint(veil);
                    row(contents, accent, number(call, "symbolScale"), dpX, slots);
                } finally { lens.endRecording(); }
                if (lensPressure != progress || lensBend != bend || !lastLens.equals(local)) {
                    // Broaden the refracting rim without magnifying the centre
                    // or increasing the number of samples in the shader.
                    float band = Math.min(15f, Math.min(w / dpX, h / dp) * .27f);
                    lens.setRenderEffect(effect(selectionLens, local, band * progress, 14 * progress, true));
                    lastLens.set(local);
                    lensBend = bend;
                }
                lensPressure = progress;
                lens.setAlpha(blend);
                canvas.drawRenderNode(lens);
            }
            int tint = dark ? Color.WHITE : Color.BLACK;
            canvas.drawColor(Color.argb(Math.round(25.5f * (1 - progress)),
                    Color.red(tint), Color.green(tint), Color.blue(tint)));
            canvas.drawColor(Color.argb(Math.round(7.65f * progress), 0, 0, 0));
            int glowAlpha = Math.round((dark ? 10 : 15) * lift);
            if (glowAlpha > 0) {
                // Use the existing clip. Keep the light above the symbols.
                glow.setAlpha(glowAlpha);
                canvas.save();
                canvas.translate(x + (bend * .21f - .20f) * w, selection.top);
                canvas.scale(w * .54f, h * .28f);
                canvas.drawRect(-1, -1, 1, 1, glow);
                canvas.restore();
            }
            canvas.restore();
            if (progress > 0f) {
                shade.setFloatUniform("center", x, y);
                shade.setFloatUniform("unit", dpX, dp);
                shade.setFloatUniform("halfBox", w / (2 * dpX), h / (2 * dp));
                shade.setFloatUniform("radii", corners[0] / dp, corners[2] / dp);
                shade.setFloatUniform("strength", lift);
                canvas.drawRect(selection.left - 10 * dpX, selection.top - 10 * dp,
                        selection.right + 10 * dpX, selection.bottom + 10 * dp, shadow);
            }
            rim(canvas, selection, (dark ? .25f : .42f) * lift, bend);
            if (first) {
                Log.i(TAG, "Backdrop 2.0.2 active: " + trayLens.getClass().getName()
                        + ", AGSL Refraction + Dispersion + DefaultHighlight, " + bounds);
                first = false;
            }
        }

        static float number(MethodCall call, String key) {
            return ((Number) call.argument(key)).floatValue();
        }

        static void round(Path path, RectF rect) {
            float radius = Math.min(rect.width(), rect.height()) / 2;
            path.rewind();
            path.addRoundRect(rect, radius, radius, Path.Direction.CW);
        }

        void release() {
            backdrop.discardDisplayList();
            tray.discardDisplayList();
            lens.discardDisplayList();
            cache.clear();
            page = symbols = null;
        }
    }
}
