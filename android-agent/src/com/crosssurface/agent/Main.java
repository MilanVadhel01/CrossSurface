package com.crosssurface.agent;

import android.net.LocalServerSocket;
import android.net.LocalSocket;
import android.system.Os;
import android.system.OsConstants;

import java.io.BufferedInputStream;
import java.io.BufferedOutputStream;
import java.io.DataInputStream;
import java.io.EOFException;
import java.io.FileDescriptor;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;

/**
 * Privileged (uid 2000) Android input agent running via app_process.
 * Speaks CrossSurface Binary Protocol v1 over localabstract:crosssurface
 * and injects physical-grade HID mouse & keyboard reports through /dev/uhid.
 */
public final class Main {
    private static final String SOCKET_NAME = "crosssurface";
    private static final byte MAGIC_0 = 'C';
    private static final byte MAGIC_1 = 'S';
    private static final byte PROTOCOL_VERSION = 1;

    private static final byte MSG_HELLO = 0x01;
    private static final byte MSG_HELLO_ACK = 0x02;
    private static final byte MSG_HEARTBEAT = 0x03;
    private static final byte MSG_HEARTBEAT_ACK = 0x04;
    private static final byte MSG_OWNERSHIP_CHANGED = 0x05;
    private static final byte MSG_RELEASE_ALL = 0x06;
    private static final byte MSG_MOUSE_MOVE_REL = 0x10;
    private static final byte MSG_MOUSE_BUTTON = 0x12;
    private static final byte MSG_MOUSE_SCROLL = 0x13;
    private static final byte MSG_KEY_EVENT = 0x20;
    private static final byte MSG_DEVICE_METRICS = 0x40;

    // Linux <linux/uhid.h> constants (packed struct uhid_event = 4376 bytes)
    private static final int UHID_DESTROY = 1;
    private static final int UHID_CREATE2 = 11;
    private static final int UHID_INPUT2 = 12;
    private static final int UHID_EVENT_SIZE = 4376;
    private static final int BUS_VIRTUAL = 0x06;

    // Standard Relative Mouse HID Report Descriptor (5 buttons, X, Y, Wheel, AC Pan)
    private static final byte[] MOUSE_REPORT_DESC = new byte[] {
        0x05, 0x01,       // Usage Page (Generic Desktop)
        0x09, 0x02,       // Usage (Mouse)
        (byte) 0xA1, 0x01,// Collection (Application)
        0x09, 0x01,       //   Usage (Pointer)
        (byte) 0xA1, 0x00,//   Collection (Physical)
        0x05, 0x09,       //     Usage Page (Button)
        0x19, 0x01,       //     Usage Minimum (Button 1)
        0x29, 0x05,       //     Usage Maximum (Button 5)
        0x15, 0x00,       //     Logical Minimum (0)
        0x25, 0x01,       //     Logical Maximum (1)
        (byte) 0x95, 0x05,       //     Report Count (5)
        0x75, 0x01,       //     Report Size (1)
        (byte) 0x81, 0x02,//     Input (Data, Variable, Absolute)
        (byte) 0x95, 0x01,       //     Report Count (1)
        0x75, 0x03,       //     Report Size (3)
        (byte) 0x81, 0x03,//     Input (Constant)
        0x05, 0x01,       //     Usage Page (Generic Desktop)
        0x09, 0x30,       //     Usage (X)
        0x09, 0x31,       //     Usage (Y)
        0x09, 0x38,       //     Usage (Wheel)
        0x15, (byte) 0x81,//     Logical Minimum (-127)
        0x25, 0x7F,       //     Logical Maximum (127)
        0x75, 0x08,       //     Report Size (8)
        (byte) 0x95, 0x03,       //     Report Count (3)
        (byte) 0x81, 0x06,//     Input (Data, Variable, Relative)
        0x05, 0x0C,       //     Usage Page (Consumer)
        0x0A, 0x38, 0x02, //     Usage (AC Pan - horizontal scroll)
        0x15, (byte) 0x81,//     Logical Minimum (-127)
        0x25, 0x7F,       //     Logical Maximum (127)
        0x75, 0x08,       //     Report Size (8)
        (byte) 0x95, 0x01,       //     Report Count (1)
        (byte) 0x81, 0x06,//     Input (Data, Variable, Relative)
        (byte) 0xC0,      //   End Collection
        (byte) 0xC0       // End Collection
    };

    // Standard 8-byte HID Boot Keyboard Report Descriptor (Modifiers + 6 simultaneous keys)
    private static final byte[] KEYBOARD_REPORT_DESC = new byte[] {
        0x05, 0x01,       // Usage Page (Generic Desktop)
        0x09, 0x06,       // Usage (Keyboard)
        (byte) 0xA1, 0x01,// Collection (Application)
        0x05, 0x07,       //   Usage Page (Keyboard/Keypad)
        0x19, (byte) 0xE0,//   Usage Minimum (Left Control)
        0x29, (byte) 0xE7,//   Usage Maximum (Right GUI)
        0x15, 0x00,       //   Logical Minimum (0)
        0x25, 0x01,       //   Logical Maximum (1)
        0x75, 0x01,       //   Report Size (1)
        (byte) 0x95, 0x08,       //   Report Count (8)
        (byte) 0x81, 0x02,//   Input (Data, Variable, Absolute)
        (byte) 0x95, 0x01,       //   Report Count (1)
        0x75, 0x08,       //   Report Size (8)
        (byte) 0x81, 0x03,//   Input (Constant - reserved byte)
        (byte) 0x95, 0x06,       //   Report Count (6)
        0x75, 0x08,       //   Report Size (8)
        0x15, 0x00,       //   Logical Minimum (0)
        0x25, (byte) 0x94,//   Logical Maximum (148)
        0x05, 0x07,       //   Usage Page (Keyboard/Keypad)
        0x19, 0x00,       //   Usage Minimum (0)
        0x29, (byte) 0x94,//   Usage Maximum (148)
        (byte) 0x81, 0x00,//   Input (Data, Array)
        (byte) 0xC0       // End Collection
    };

    private FileDescriptor mouseFd;
    private FileDescriptor keyboardFd;
    private int mouseButtonsMask = 0;
    private int keyboardModifierMask = 0;
    private final byte[] activeKeys = new byte[6];
    private int txSequence = 1;
    private int displayWidth = 1080;
    private int displayHeight = 2400;

    public static void main(String[] args) {
        System.out.println("CrossSurface Agent starting (uid=" + Os.getuid() + ")...");
        new Main().run();
    }

    private void run() {
        try {
            initUhidDevices();
            System.out.println("UHID virtual mouse and keyboard registered.");
        } catch (Exception e) {
            System.err.println("FATAL: Failed to initialize /dev/uhid: " + e.getMessage());
            e.printStackTrace();
            System.exit(2);
            return;
        }

        try (LocalServerSocket server = new LocalServerSocket(SOCKET_NAME)) {
            System.out.println("Listening on localabstract:" + SOCKET_NAME);
            while (true) {
                try (LocalSocket client = server.accept()) {
                    System.out.println("Host connected.");
                    handleClient(client);
                } catch (EOFException eof) {
                    System.out.println("Host disconnected cleanly.");
                } catch (Exception ex) {
                    System.err.println("Client session error: " + ex.getMessage());
                } finally {
                    releaseAllInputs();
                }
            }
        } catch (Exception e) {
            System.err.println("Server socket error: " + e.getMessage());
            e.printStackTrace();
        } finally {
            closeUhidDevices();
        }
    }

    private void handleClient(LocalSocket client) throws IOException {
        DataInputStream in = new DataInputStream(new BufferedInputStream(client.getInputStream(), 16384));
        BufferedOutputStream out = new BufferedOutputStream(client.getOutputStream(), 4096);

        byte[] header = new byte[12];
        while (true) {
            in.readFully(header);
            if (header[0] != MAGIC_0 || header[1] != MAGIC_1) {
                throw new IOException("Invalid magic header");
            }
            if (header[2] != PROTOCOL_VERSION) {
                throw new IOException("Unsupported protocol version: " + header[2]);
            }

            byte type = header[3];
            ByteBuffer hb = ByteBuffer.wrap(header).order(ByteOrder.LITTLE_ENDIAN);
            int seq = hb.getInt(4);
            int len = hb.getInt(8);
            if (len < 0 || len > 1024 * 1024) {
                throw new IOException("Invalid payload length: " + len);
            }

            byte[] payload = len == 0 ? new byte[0] : new byte[len];
            if (len > 0) {
                in.readFully(payload);
            }

            switch (type) {
                case MSG_HELLO:
                    sendFrame(out, MSG_HELLO_ACK, seq, "{\"status\":\"ok\",\"backend\":\"uhid\"}".getBytes(StandardCharsets.UTF_8));
                    sendDeviceMetrics(out);
                    break;
                case MSG_HEARTBEAT:
                    sendFrame(out, MSG_HEARTBEAT_ACK, seq, new byte[0]);
                    break;
                case MSG_OWNERSHIP_CHANGED:
                    handleOwnershipChanged(payload);
                    break;
                case MSG_RELEASE_ALL:
                    releaseAllInputs();
                    break;
                case MSG_MOUSE_MOVE_REL:
                    handleMouseMoveRel(payload);
                    break;
                case MSG_MOUSE_BUTTON:
                    handleMouseButton(payload);
                    break;
                case MSG_MOUSE_SCROLL:
                    handleMouseScroll(payload);
                    break;
                case MSG_KEY_EVENT:
                    handleKeyEvent(payload);
                    break;
                default:
                    break;
            }
        }
    }

    private void handleOwnershipChanged(byte[] payload) throws IOException {
        if (payload.length < 1) return;
        int target = payload[0] & 0xFF;
        if (target == 0) {
            releaseAllInputs();
            return;
        }

        // Physical Overlay entry: home cursor to top-left (0,0) and move to normalized entry spot.
        if (payload.length >= 6 && payload[1] == 1) {
            ByteBuffer bb = ByteBuffer.wrap(payload).order(ByteOrder.LITTLE_ENDIAN);
            int normX16 = bb.getShort(2) & 0xFFFF;
            int normY16 = bb.getShort(4) & 0xFFFF;
            homeAndPositionOverlayCursor(normX16, normY16);
        }
    }

    private void homeAndPositionOverlayCursor(int normX16, int normY16) throws IOException {
        // Drive cursor reliably to (0,0) top-left corner, then pause briefly so velocity acceleration resets.
        for (int i = 0; i < 16; i++) {
            sendMouseReport(mouseButtonsMask, -127, -127, 0, 0);
            sleepQuietly(1);
        }
        sleepQuietly(10);

        // Scale normalized [0..65535] into gentle low-acceleration HID steps (~0.55 dots/px at step <= 10).
        int targetDotsX = (int) Math.round((normX16 / 65535.0) * displayWidth * 0.55);
        int targetDotsY = (int) Math.round((normY16 / 65535.0) * displayHeight * 0.55);

        int remX = targetDotsX;
        int remY = targetDotsY;
        while (remX > 0 || remY > 0) {
            int stepX = Math.min(remX, 10);
            int stepY = Math.min(remY, 10);
            sendMouseReport(mouseButtonsMask, stepX, stepY, 0, 0);
            remX -= stepX;
            remY -= stepY;
            sleepQuietly(1);
        }
    }

    private static void sleepQuietly(long ms) {
        try {
            Thread.sleep(ms);
        } catch (InterruptedException ignored) {
        }
    }

    private void sendDeviceMetrics(BufferedOutputStream out) throws IOException {
        int width = 1080;
        int height = 2400;
        int rotation = 0;
        int density = 440;
        try {
            Class<?> dmgClass = Class.forName("android.hardware.display.DisplayManagerGlobal");
            Object dmg = dmgClass.getMethod("getInstance").invoke(null);
            Object info = dmgClass.getMethod("getDisplayInfo", int.class).invoke(dmg, 0);
            if (info != null) {
                Class<?> diClass = info.getClass();
                width = diClass.getField("logicalWidth").getInt(info);
                height = diClass.getField("logicalHeight").getInt(info);
                rotation = diClass.getField("rotation").getInt(info);
                density = diClass.getField("logicalDensityDpi").getInt(info);
            }
        } catch (Throwable ignored) {
        }
        displayWidth = width;
        displayHeight = height;

        ByteBuffer buf = ByteBuffer.allocate(10).order(ByteOrder.LITTLE_ENDIAN);
        buf.putShort((short) width);
        buf.putShort((short) height);
        buf.put((byte) rotation);
        buf.putShort((short) density);
        buf.put((byte) 0);
        buf.put((byte) 0);
        buf.put((byte) 1); // UHID available
        sendFrame(out, MSG_DEVICE_METRICS, txSequence++, buf.array());
    }

    private void sendFrame(BufferedOutputStream out, byte type, int seq, byte[] payload) throws IOException {
        ByteBuffer frame = ByteBuffer.allocate(12 + payload.length).order(ByteOrder.LITTLE_ENDIAN);
        frame.put(MAGIC_0);
        frame.put(MAGIC_1);
        frame.put(PROTOCOL_VERSION);
        frame.put(type);
        frame.putInt(seq);
        frame.putInt(payload.length);
        frame.put(payload);
        out.write(frame.array());
        out.flush();
    }

    private void handleMouseMoveRel(byte[] payload) throws IOException {
        if (payload.length < 4) return;
        ByteBuffer bb = ByteBuffer.wrap(payload).order(ByteOrder.LITTLE_ENDIAN);
        int dx = bb.getShort(0);
        int dy = bb.getShort(2);

        while (dx != 0 || dy != 0) {
            int stepX = clampByte(dx);
            int stepY = clampByte(dy);
            sendMouseReport(mouseButtonsMask, stepX, stepY, 0, 0);
            dx -= stepX;
            dy -= stepY;
        }
    }

    private void handleMouseButton(byte[] payload) throws IOException {
        if (payload.length < 2) return;
        int button = payload[0] & 0xFF; // 1=L, 2=R, 3=M, 4=X1, 5=X2
        boolean down = payload[1] != 0;
        if (button < 1 || button > 5) return;

        int bit = 1 << (button - 1);
        if (down) mouseButtonsMask |= bit;
        else mouseButtonsMask &= ~bit;

        sendMouseReport(mouseButtonsMask, 0, 0, 0, 0);
    }

    private void handleMouseScroll(byte[] payload) throws IOException {
        if (payload.length < 4) return;
        ByteBuffer bb = ByteBuffer.wrap(payload).order(ByteOrder.LITTLE_ENDIAN);
        int vRaw = bb.getShort(0); // Windows WHEEL_DELTA = 120 per notch
        int hRaw = bb.getShort(2);

        int vSteps = scaleScroll(vRaw);
        int hSteps = scaleScroll(hRaw);
        if (vSteps != 0 || hSteps != 0) {
            sendMouseReport(mouseButtonsMask, 0, 0, vSteps, hSteps);
        }
    }

    private static int scaleScroll(int rawDelta) {
        if (rawDelta == 0) return 0;
        int steps = rawDelta / 120;
        if (steps == 0) steps = rawDelta > 0 ? 1 : -1;
        return clampByte(steps);
    }

    private void handleKeyEvent(byte[] payload) throws IOException {
        if (payload.length < 5) return;
        int hidUsage = payload[0] & 0xFF;
        boolean down = payload[3] != 0;
        int modMask = payload[4] & 0xFF;

        keyboardModifierMask = modMask;

        if (hidUsage >= 0xE0 && hidUsage <= 0xE7) {
            int bit = 1 << (hidUsage - 0xE0);
            if (down) keyboardModifierMask |= bit;
            else keyboardModifierMask &= ~bit;
        } else if (hidUsage > 0 && hidUsage <= 0x94) {
            if (down) {
                addActiveKey((byte) hidUsage);
            } else {
                removeActiveKey((byte) hidUsage);
            }
        }

        sendKeyboardReport();
    }

    private void addActiveKey(byte usage) {
        for (byte k : activeKeys) {
            if (k == usage) return;
        }
        for (int i = 0; i < activeKeys.length; i++) {
            if (activeKeys[i] == 0) {
                activeKeys[i] = usage;
                return;
            }
        }
    }

    private void removeActiveKey(byte usage) {
        for (int i = 0; i < activeKeys.length; i++) {
            if (activeKeys[i] == usage) {
                activeKeys[i] = 0;
            }
        }
    }

    private void releaseAllInputs() {
        try {
            if (mouseButtonsMask != 0) {
                mouseButtonsMask = 0;
                sendMouseReport(0, 0, 0, 0, 0);
            }
            if (keyboardModifierMask != 0 || hasActiveKeys()) {
                keyboardModifierMask = 0;
                Arrays.fill(activeKeys, (byte) 0);
                sendKeyboardReport();
            }
        } catch (IOException ignored) {
        }
    }

    private boolean hasActiveKeys() {
        for (byte k : activeKeys) {
            if (k != 0) return true;
        }
        return false;
    }

    private void sendMouseReport(int buttons, int dx, int dy, int wheel, int hWheel) throws IOException {
        byte[] report = new byte[] {
            (byte) (buttons & 0x1F),
            (byte) clampByte(dx),
            (byte) clampByte(dy),
            (byte) clampByte(wheel),
            (byte) clampByte(hWheel)
        };
        writeUhidInput(mouseFd, report);
    }

    private void sendKeyboardReport() throws IOException {
        byte[] report = new byte[8];
        report[0] = (byte) (keyboardModifierMask & 0xFF);
        report[1] = 0;
        System.arraycopy(activeKeys, 0, report, 2, 6);
        writeUhidInput(keyboardFd, report);
    }

    private void initUhidDevices() throws Exception {
        mouseFd = Os.open("/dev/uhid", OsConstants.O_RDWR, 0);
        writeUhidCreate(mouseFd, "CrossSurface Mouse", MOUSE_REPORT_DESC, 0x0001);

        keyboardFd = Os.open("/dev/uhid", OsConstants.O_RDWR, 0);
        writeUhidCreate(keyboardFd, "CrossSurface Keyboard", KEYBOARD_REPORT_DESC, 0x0002);
    }

    private void closeUhidDevices() {
        destroyUhid(mouseFd);
        mouseFd = null;
        destroyUhid(keyboardFd);
        keyboardFd = null;
    }

    private static void destroyUhid(FileDescriptor fd) {
        if (fd == null) return;
        try {
            byte[] buf = new byte[UHID_EVENT_SIZE];
            ByteBuffer bb = ByteBuffer.wrap(buf).order(ByteOrder.LITTLE_ENDIAN);
            bb.putInt(0, UHID_DESTROY);
            Os.write(fd, buf, 0, buf.length);
        } catch (Exception ignored) {
        }
        try {
            Os.close(fd);
        } catch (Exception ignored) {
        }
    }

    private static void writeUhidCreate(FileDescriptor fd, String name, byte[] reportDesc, int productId) throws Exception {
        byte[] buf = new byte[UHID_EVENT_SIZE];
        ByteBuffer bb = ByteBuffer.wrap(buf).order(ByteOrder.LITTLE_ENDIAN);

        bb.putInt(0, UHID_CREATE2);
        byte[] nameBytes = name.getBytes(StandardCharsets.UTF_8);
        System.arraycopy(nameBytes, 0, buf, 4, Math.min(nameBytes.length, 127));
        // offset 4 + 128 + 64 + 64 = 260
        bb.putShort(260, (short) reportDesc.length);
        bb.putShort(262, (short) BUS_VIRTUAL);
        bb.putInt(264, 0x18D1); // vendor
        bb.putInt(268, productId); // product
        bb.putInt(272, 1); // version
        bb.putInt(276, 0); // country
        System.arraycopy(reportDesc, 0, buf, 280, reportDesc.length);

        int written = Os.write(fd, buf, 0, buf.length);
        if (written != buf.length) {
            throw new IOException("Short write on UHID_CREATE2: " + written);
        }
    }

    private static void writeUhidInput(FileDescriptor fd, byte[] report) throws IOException {
        if (fd == null) return;
        byte[] buf = new byte[UHID_EVENT_SIZE];
        ByteBuffer bb = ByteBuffer.wrap(buf).order(ByteOrder.LITTLE_ENDIAN);
        bb.putInt(0, UHID_INPUT2);
        bb.putShort(4, (short) report.length);
        System.arraycopy(report, 0, buf, 6, report.length);
        try {
            Os.write(fd, buf, 0, buf.length);
        } catch (Exception e) {
            throw new IOException("UHID_INPUT2 write failed: " + e.getMessage(), e);
        }
    }

    private static int clampByte(int value) {
        if (value > 127) return 127;
        if (value < -127) return -127;
        return value;
    }
}
