package com.firedrill.mobile.hands;

import android.content.Context;
import android.util.Log;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;
import com.google.mediapipe.framework.image.*;
import com.google.mediapipe.tasks.core.BaseOptions;
import com.google.mediapipe.tasks.vision.core.RunningMode;
import com.google.mediapipe.tasks.vision.handlandmarker.*;

/**
 * One outstanding LIVE_STREAM frame at a time. Results are written into a direct buffer owned by Unity, so after
 * {@link #close()} or {@link #abandon()} no callback may touch it: every writer checks {@code output} and the frame
 * timestamp under the lock.
 */
public final class HandBridge {
    private final HandLandmarker detector;
    private FloatBuffer output;
    private long active, ready, lastMs = -1;
    public HandBridge(Context context) {
        BaseOptions base = BaseOptions.builder().setModelAssetPath("hand_landmarker.task").build();
        detector = HandLandmarker.createFromOptions(context, HandLandmarker.HandLandmarkerOptions.builder()
            .setBaseOptions(base).setRunningMode(RunningMode.LIVE_STREAM).setNumHands(1)
            .setResultListener(this::result).setErrorListener(e -> {
                Log.e("HandProbe", "Inference failed", e);
                synchronized (this) { if (active != 0 && output != null) { output.put(63,0); ready = active; } }
            }).build());
    }
    public synchronized void bind(ByteBuffer data) {
        output = data.order(ByteOrder.nativeOrder()).asFloatBuffer();
    }
    public synchronized void submit(ByteBuffer rgba, int width, int height, long frame, long ns) {
        if (output == null) return; // closed
        if (active != 0) throw new IllegalStateException("Outstanding hand frame");
        active = frame;
        lastMs = Math.max(lastMs + 1, ns / 1000000);
        MPImage image = new ByteBufferImageBuilder(rgba, width, height, MPImage.IMAGE_FORMAT_RGBA).build();
        try { detector.detectAsync(image,lastMs); }
        catch (RuntimeException e) { Log.e("HandProbe", "Rejected frame", e); output.put(63,0); ready = active; }
        finally { image.close(); }
    }
    private synchronized void result(HandLandmarkerResult result, MPImage image) {
        // A late result of an abandoned frame carries an older timestamp than lastMs and is dropped here.
        if (active == 0 || output == null || result.timestampMs() != lastMs) return;
        boolean found = !result.landmarks().isEmpty();
        output.put(63, found ? 1 : 0);
        if (found) {
            int i = 0;
            for (var joint : result.landmarks().get(0)) {
                output.put(i++,joint.x()); output.put(i++,joint.y()); output.put(i++,joint.z());
            }
            output.put(64, result.handedness().get(0).get(0).categoryName().equals("Right") ? 1 : -1);
        }
        ready = active;
    }
    public synchronized long poll() {
        long id = ready;
        if (id != 0) { ready = 0; active = 0; }
        return id;
    }
    /** Give up on the outstanding frame (no result in time) so the next one can be submitted. */
    public synchronized void abandon() {
        active = 0;
        ready = 0;
    }
    public void close() {
        // Detach the Unity buffer first under the lock, then close outside it: the graph thread may be waiting
        // on this lock to deliver a result, and close() waits for the graph.
        synchronized (this) { output = null; active = 0; ready = 0; }
        detector.close();
    }
}
