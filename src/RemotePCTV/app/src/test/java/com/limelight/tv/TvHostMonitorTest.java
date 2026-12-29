package com.limelight.tv;

import android.app.Activity;
import android.content.Intent;
import android.content.ServiceConnection;
import android.os.Looper;

import com.limelight.computers.ComputerManagerListener;
import com.limelight.computers.ComputerManagerService;
import com.limelight.nvstream.http.ComputerDetails;

import org.junit.After;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.LooperMode;

import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.LinkedBlockingQueue;
import java.util.concurrent.TimeUnit;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = 33)
@LooperMode(LooperMode.Mode.PAUSED)
public class TvHostMonitorTest implements TvHostMonitor.Listener {
    public static class HostActivity extends Activity {
        ServiceConnection connection;
        int unbinds;

        @Override public boolean bindService(Intent request, ServiceConnection next, int flags) {
            assertEquals(ComputerManagerService.class.getName(), request.getComponent().getClassName());
            connection = next;
            return true;
        }

        @Override public void unbindService(ServiceConnection previous) {
            assertSame(connection, previous);
            connection = null;
            unbinds++;
        }
    }

    // Never create the service lifecycle, database, mDNS agent or actual network polls.
    private static class FakeBinder extends ComputerManagerService.ComputerManagerBinder {
        final List<ComputerDetails> saved = new ArrayList<>();
        final LinkedBlockingQueue<Thread> waiters = new LinkedBlockingQueue<>();
        ComputerManagerListener current;
        int starts, stops;

        FakeBinder(ComputerManagerService service) { service.super(); }

        @Override public void waitForReady() { waiters.add(Thread.currentThread()); }

        void awaitPostedStart() throws InterruptedException {
            Thread waiter = waiters.poll(5, TimeUnit.SECONDS);
            assertNotNull(waiter);
            assertNotSame(Looper.getMainLooper().getThread(), waiter);
            waiter.join(5000);
            assertFalse(waiter.isAlive());
        }

        @Override public void startPolling(ComputerManagerListener listener) {
            assertSame(Looper.getMainLooper(), Looper.myLooper());
            current = listener;
            starts++;
            for (ComputerDetails host : saved) listener.notifyComputerUpdated(host);
        }

        @Override public void stopPolling() {
            assertSame(Looper.getMainLooper(), Looper.myLooper());
            current = null;
            stops++;
        }
    }

    private ActivityController<HostActivity> controller;
    private HostActivity activity;
    private FakeBinder manager;
    private TvHostMonitor monitor;
    private final List<List<ComputerDetails>> updates = new ArrayList<>();
    private int failures;

    @Before public void setUp() {
        controller = Robolectric.buildActivity(HostActivity.class).setup();
        activity = controller.get();
        manager = new FakeBinder(new ComputerManagerService());
        monitor = new TvHostMonitor(activity, this);
    }

    @After public void tearDown() {
        monitor.destroy();
        controller.close();
    }

    @Override public void hostsChanged(List<ComputerDetails> hosts) {
        assertSame(Looper.getMainLooper(), Looper.myLooper());
        updates.add(hosts);
    }

    @Override public void discoveryUnavailable() {
        assertSame(Looper.getMainLooper(), Looper.myLooper());
        failures++;
    }

    private static ComputerDetails host(String uuid, String name) {
        ComputerDetails pc = new ComputerDetails();
        pc.uuid = uuid;
        pc.name = name;
        pc.remoteAddress = new ComputerDetails.AddressTuple("192.0.2.1", 47989);
        return pc;
    }

    private void deliverStart() throws InterruptedException {
        manager.awaitPostedStart();
        shadowOf(Looper.getMainLooper()).idle();
    }

    @Test public void deliversCompleteStableSnapshotsAndDropsRemovedHosts() throws Exception {
        manager.saved.add(host("a", "First"));
        manager.saved.add(host("b", "Second"));
        manager.saved.add(host("a", "Renamed"));
        manager.saved.add(new ComputerDetails());
        monitor.resume();
        activity.connection.onServiceConnected(null, manager);
        deliverStart();
        assertEquals(1, updates.size());
        assertEquals(2, updates.get(0).size());
        assertEquals("Renamed", updates.get(0).get(0).name);
        assertEquals("b", updates.get(0).get(1).uuid);

        ComputerDetails changed = host("a", "New");
        ComputerManagerListener old = manager.current;
        Thread poll = new Thread(() -> old.notifyComputerUpdated(changed));
        poll.start();
        poll.join(5000);
        assertFalse(poll.isAlive());
        changed.name = "Later";
        changed.remoteAddress.port = 50000;
        shadowOf(Looper.getMainLooper()).idle();
        assertEquals("New", updates.get(1).get(0).name);
        assertEquals(47989, updates.get(1).get(0).remoteAddress.port);
        assertEquals("b", updates.get(1).get(1).uuid);
        assertEquals("Renamed", updates.get(0).get(0).name);

        monitor.pause();
        assertEquals(1, manager.stops);
        manager.saved.clear();
        monitor.resume();
        old.notifyComputerUpdated(changed);
        deliverStart();
        assertEquals(3, updates.size());
        assertTrue(updates.get(2).isEmpty());
    }

    @Test public void queuedReadyCannotStealOrStopTheNextActivityListener() throws Exception {
        monitor.resume();
        activity.connection.onServiceConnected(null, manager);
        manager.awaitPostedStart();
        monitor.pause();
        ComputerManagerListener other = host -> {};
        manager.startPolling(other);
        shadowOf(Looper.getMainLooper()).idle();
        monitor.destroy();
        assertSame(other, manager.current);
        assertEquals(1, manager.starts);
        assertEquals(0, manager.stops);
        assertEquals(1, activity.unbinds);
        assertTrue(updates.isEmpty());
    }

    @Test public void destroyReleasesPendingBindAndIgnoresLateCallbacks() {
        monitor.resume();
        ServiceConnection late = activity.connection;
        monitor.destroy();
        late.onServiceConnected(null, manager);
        late.onServiceDisconnected(null);
        monitor.resume();
        shadowOf(Looper.getMainLooper()).idle();
        assertEquals(1, activity.unbinds);
        assertNull(activity.connection);
        assertEquals(0, manager.starts);
        assertEquals(0, failures);
    }

    @Test public void unavailableBindingCanRetryOnReturn() throws Exception {
        monitor.resume();
        ServiceConnection old = activity.connection;
        old.onNullBinding(null);
        assertEquals(1, failures);
        assertEquals(1, activity.unbinds);
        monitor.pause();
        monitor.resume();
        activity.connection.onServiceConnected(null, manager);
        old.onBindingDied(null);
        deliverStart();
        assertEquals(1, failures);
        assertEquals(1, updates.size());
    }
}
