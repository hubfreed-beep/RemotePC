package com.limelight.tv;

import android.app.Activity;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.ServiceConnection;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.util.Log;

import com.limelight.computers.ComputerManagerListener;
import com.limelight.computers.ComputerManagerService;
import com.limelight.computers.ComputerManagerService.ComputerManagerBinder;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.ComputerDetails.AddressTuple;

import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;

/** All lifecycle calls and listener deliveries run on the main thread. */
final class TvHostMonitor {
    interface Listener {
        void hostsChanged(List<ComputerDetails> hosts);
        void discoveryUnavailable();
    }

    private final Activity activity;
    private final Listener listener;
    private final Handler main = new Handler(Looper.getMainLooper());
    private Binding binding;
    private Session session;
    private boolean resumed, destroyed;

    TvHostMonitor(Activity activity, Listener listener) {
        this.activity = activity;
        this.listener = listener;
    }

    void resume() {
        if (destroyed || resumed) return;
        resumed = true;
        session = new Session();
        // Includes the initial service bind and its own discovery-service bind.
        main.postDelayed(session.timeout, 15_000);
        if (binding != null) {
            if (binding.manager != null) session.awaitReady(binding.manager);
            return;
        }

        Binding next = new Binding();
        binding = next;
        boolean bound;
        try {
            bound = activity.bindService(new Intent(activity, ComputerManagerService.class),
                    next, Context.BIND_AUTO_CREATE);
        } catch (SecurityException | IllegalStateException failure) {
            bound = false;
        }
        if (!bound) next.failed();
    }

    void pause() {
        resumed = false;
        stopSession();
        // Retain the binding across navigation, like PcView and AppView. Only the
        // foreground activity should own the service's single polling listener.
    }

    void destroy() {
        destroyed = true;
        pause();
        unbind();
        main.removeCallbacksAndMessages(null);
    }

    private void stopSession() {
        Session previous = session;
        session = null;
        if (previous == null) return;
        main.removeCallbacks(previous.timeout);
        if (previous.waiter != null) previous.waiter.interrupt();
        if (previous.owner != null) {
            // Never defer this to a worker. Another activity can start polling as
            // soon as onPause returns. Do not wait for network operations to finish.
            try {
                previous.owner.stopPolling();
            } catch (RuntimeException failure) {
                Log.w("TvHostMonitor", "Cannot stop discovery", failure);
            }
        }
    }

    private void unbind() {
        Binding previous = binding;
        binding = null;
        if (previous == null) return;
        try {
            activity.unbindService(previous);
        } catch (IllegalArgumentException ignored) {
            // bindService can fail before Android registers the connection.
        }
    }

    private final class Binding implements ServiceConnection {
        ComputerManagerBinder manager;

        @Override public void onServiceConnected(ComponentName name, IBinder service) {
            if (binding != this) return;
            if (!(service instanceof ComputerManagerBinder)) {
                failed();
                return;
            }
            manager = (ComputerManagerBinder) service;
            if (session != null) session.awaitReady(manager);
        }

        @Override public void onServiceDisconnected(ComponentName name) { failed(); }
        @Override public void onBindingDied(ComponentName name) { failed(); }
        @Override public void onNullBinding(ComponentName name) { failed(); }

        void failed() {
            if (binding != this) return;
            stopSession();
            unbind();
            if (resumed) listener.discoveryUnavailable();
        }
    }

    // A new session per resume is both a cancellation token and a fresh host list.
    private final class Session implements ComputerManagerListener {
        final LinkedHashMap<String, ComputerDetails> hosts = new LinkedHashMap<>();
        final Runnable timeout = () -> {
            if (session == this) binding.failed();
        };
        Thread waiter;
        ComputerManagerBinder owner;
        boolean replaying;

        void awaitReady(ComputerManagerBinder manager) {
            if (waiter != null || owner != null) return;
            waiter = new Thread(() -> {
                try {
                    manager.waitForReady();
                } catch (RuntimeException failure) {
                    main.post(timeout);
                    return;
                }
                // waitForReady returns on interruption as well as success.
                if (!Thread.currentThread().isInterrupted()) main.post(() -> start(manager));
            }, "TV host discovery readiness");
            waiter.start();
        }

        private void start(ComputerManagerBinder manager) {
            if (session != this) return;
            main.removeCallbacks(timeout);
            waiter = null;
            owner = manager;
            replaying = true;
            try {
                // The binder synchronously replays all saved hosts before returning.
                manager.startPolling(this);
            } catch (RuntimeException failure) {
                binding.failed();
                return;
            } finally {
                replaying = false;
            }
            publish(); // Also report an empty database after the last PC is removed.
        }

        @Override public void notifyComputerUpdated(ComputerDetails details) {
            if (details == null || details.uuid == null || details.uuid.trim().isEmpty()) return;
            // The service reuses details across polls. Copy before leaving its callback.
            ComputerDetails host = snapshot(details);
            String key = host.uuid.toLowerCase(Locale.ROOT);
            if (Looper.myLooper() == main.getLooper() && replaying) {
                hosts.put(key, host);
            } else {
                main.post(() -> {
                    if (session != this) return;
                    hosts.put(key, host);
                    publish();
                });
            }
        }

        private void publish() {
            if (session == this) {
                listener.hostsChanged(Collections.unmodifiableList(new ArrayList<>(hosts.values())));
            }
        }
    }

    private static ComputerDetails snapshot(ComputerDetails source) {
        ComputerDetails copy = new ComputerDetails(source);
        // Moonlight's copy constructor shares mutable address tuples, including
        // remoteAddress.port which the next poll can update in place.
        copy.localAddress = copyAddress(source.localAddress);
        copy.remoteAddress = copyAddress(source.remoteAddress);
        copy.manualAddress = copyAddress(source.manualAddress);
        copy.ipv6Address = copyAddress(source.ipv6Address);
        copy.activeAddress = copyAddress(source.activeAddress);
        return copy;
    }

    private static AddressTuple copyAddress(AddressTuple address) {
        return address == null ? null : new AddressTuple(address.address, address.port);
    }
}
