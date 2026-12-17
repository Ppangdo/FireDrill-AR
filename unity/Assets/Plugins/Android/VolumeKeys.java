package com.firedrill.mobile;

import android.app.Activity;
import android.os.SystemClock;
import android.view.KeyEvent;
import android.view.Window;

import java.lang.reflect.InvocationHandler;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Proxy;
import java.util.concurrent.ConcurrentLinkedQueue;

/**
 * Volume keys for the wearable emergency stop (SPEC_MOBILE 5.3). Wraps the activity window callback with a proxy so
 * it works with any Unity activity (UnityPlayerActivity or UnityPlayerGameActivity) without a custom Activity or a
 * manifest change. While capture is on the volume key events are consumed: the system volume does not change.
 * Unity polls {@link #poll()} once per frame (FireDrill.Platform.Mobile.Input.AndroidVolumeKeys).
 */
public final class VolumeKeys {
    private static final ConcurrentLinkedQueue<Long> EVENTS = new ConcurrentLinkedQueue<>();
    private static volatile boolean capture = true;
    private static volatile boolean installed;

    private VolumeKeys() { }

    public static void install(final Activity activity) {
        activity.runOnUiThread(new Runnable() {
            @Override public void run() {
                if (installed) return;
                final Window window = activity.getWindow();
                final Window.Callback original = window.getCallback();
                Object proxy = Proxy.newProxyInstance(Window.Callback.class.getClassLoader(),
                        new Class<?>[] { Window.Callback.class }, new InvocationHandler() {
                            @Override public Object invoke(Object self, Method method, Object[] args) throws Throwable {
                                if ("dispatchKeyEvent".equals(method.getName()) && args != null && args.length == 1
                                        && args[0] instanceof KeyEvent && handle((KeyEvent) args[0])) {
                                    return Boolean.TRUE;
                                }
                                try {
                                    return method.invoke(original, args);
                                } catch (InvocationTargetException e) {
                                    throw e.getCause();
                                }
                            }
                        });
                window.setCallback((Window.Callback) proxy);
                installed = true;
            }
        });
    }

    static boolean handle(KeyEvent e) {
        int code = e.getKeyCode();
        if (code != KeyEvent.KEYCODE_VOLUME_UP && code != KeyEvent.KEYCODE_VOLUME_DOWN) return false;
        if (!capture) return false;
        int action = e.getAction();
        boolean pressed = action == KeyEvent.ACTION_DOWN;
        if ((pressed && e.getRepeatCount() == 0) || action == KeyEvent.ACTION_UP) {
            long packed = (e.getEventTime() << 2) | (code == KeyEvent.KEYCODE_VOLUME_UP ? 2L : 0L) | (pressed ? 1L : 0L);
            EVENTS.add(packed);
        }
        return true; // consumed, repeats included
    }

    /** Next event packed as (uptimeMillis &lt;&lt; 2) | (up ? 2 : 0) | (pressed ? 1 : 0), or -1 when empty. */
    public static long poll() {
        Long v = EVENTS.poll();
        return v == null ? -1L : v;
    }

    public static long now() {
        return SystemClock.uptimeMillis();
    }

    public static void setCapture(boolean on) {
        capture = on;
    }

    public static boolean isInstalled() {
        return installed;
    }
}
