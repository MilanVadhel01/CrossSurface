package com.crosssurface.companion;

import android.app.Activity;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.NetworkInterface;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.security.SecureRandom;
import java.util.Collections;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class MainActivity extends Activity {
    private static final int COMPANION_STATUS_PORT = 27192;

    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private final SecureRandom random = new SecureRandom();

    private TextView statusPill;
    private TextView ipValue;
    private TextView pinValue;
    private TextView hostValue;
    private TextView displayValue;
    private volatile boolean active;

    private final Runnable pollTask = new Runnable() {
        @Override
        public void run() {
            if (!active) return;
            refreshStatus(null);
            mainHandler.postDelayed(this, 2000);
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(buildUi());
    }

    @Override
    protected void onResume() {
        super.onResume();
        active = true;
        mainHandler.post(pollTask);
    }

    @Override
    protected void onPause() {
        active = false;
        mainHandler.removeCallbacks(pollTask);
        super.onPause();
    }

    @Override
    protected void onDestroy() {
        executor.shutdownNow();
        super.onDestroy();
    }

    private View buildUi() {
        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(Color.parseColor("#0F172A"));

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        int pad = dp(20);
        root.setPadding(pad, dp(42), pad, pad);

        TextView title = new TextView(this);
        title.setText("CrossSurface");
        title.setTextColor(Color.parseColor("#F8FAFC"));
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 26);
        title.setTypeface(null, Typeface.BOLD);
        root.addView(title);

        TextView sub = new TextView(this);
        sub.setText("Seamless Mouse & Keyboard Sharing Companion");
        sub.setTextColor(Color.parseColor("#94A3B8"));
        sub.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13);
        sub.setPadding(0, dp(2), 0, dp(16));
        root.addView(sub);

        statusPill = new TextView(this);
        statusPill.setText("CHECKING AGENT...");
        statusPill.setTextColor(Color.WHITE);
        statusPill.setTypeface(null, Typeface.BOLD);
        statusPill.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        statusPill.setPadding(dp(14), dp(8), dp(14), dp(8));
        statusPill.setBackground(roundedBox("#334155", 14));
        LinearLayout.LayoutParams pillLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        pillLp.bottomMargin = dp(16);
        root.addView(statusPill, pillLp);

        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackground(roundedBox("#1E293B", 12));
        card.setPadding(dp(16), dp(16), dp(16), dp(16));

        ipValue = addField(card, "WI-FI ADDRESS", getLocalWifiIp() + ":27190");
        pinValue = addField(card, "PAIRING PIN (AES-256-GCM)", "482910");
        hostValue = addField(card, "ACTIVE HOST", "Waiting for Windows host...");
        displayValue = addField(card, "DISPLAY", "-");

        LinearLayout.LayoutParams cardLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        cardLp.bottomMargin = dp(16);
        root.addView(card, cardLp);

        Button rotateBtn = new Button(this);
        rotateBtn.setText("Generate New Pairing PIN");
        rotateBtn.setTextColor(Color.WHITE);
        rotateBtn.setBackground(roundedBox("#2563EB", 10));
        rotateBtn.setPadding(dp(14), dp(12), dp(14), dp(12));
        rotateBtn.setOnClickListener(v -> {
            String newPin = String.format("%06d", 100000 + random.nextInt(900000));
            refreshStatus("SET_PIN " + newPin);
        });
        LinearLayout.LayoutParams btnLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        btnLp.bottomMargin = dp(16);
        root.addView(rotateBtn, btnLp);

        TextView help = new TextView(this);
        help.setText("How to connect wirelessly:\n" +
                "1. On Windows CrossSurface, click 'Start Wi-Fi Agent (via USB)' once, OR start via Wireless ADB.\n" +
                "2. Unplug the USB cable.\n" +
                "3. Enter the Wi-Fi IP and Pairing PIN shown above (or select auto-discovered phone) and click Connect Wi-Fi.");
        help.setTextColor(Color.parseColor("#94A3B8"));
        help.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        help.setLineSpacing(dp(3), 1f);
        root.addView(help);

        scroll.addView(root);
        return scroll;
    }

    private TextView addField(LinearLayout parent, String label, String initial) {
        TextView lbl = new TextView(this);
        lbl.setText(label);
        lbl.setTextColor(Color.parseColor("#94A3B8"));
        lbl.setTextSize(TypedValue.COMPLEX_UNIT_SP, 10);
        lbl.setTypeface(null, Typeface.BOLD);
        parent.addView(lbl);

        TextView val = new TextView(this);
        val.setText(initial);
        val.setTextColor(Color.parseColor("#F8FAFC"));
        val.setTextSize(TypedValue.COMPLEX_UNIT_SP, 16);
        val.setPadding(0, dp(2), 0, dp(12));
        parent.addView(val);
        return val;
    }

    private void refreshStatus(String commandLine) {
        executor.execute(() -> {
            String ip = getLocalWifiIp();
            try (Socket s = new Socket("127.0.0.1", COMPANION_STATUS_PORT)) {
                s.setSoTimeout(1000);
                if (commandLine != null) {
                    s.getOutputStream().write((commandLine + "\n").getBytes(StandardCharsets.UTF_8));
                    s.getOutputStream().flush();
                } else {
                    s.getOutputStream().write("STATUS\n".getBytes(StandardCharsets.UTF_8));
                    s.getOutputStream().flush();
                }
                BufferedReader reader = new BufferedReader(new InputStreamReader(s.getInputStream(), StandardCharsets.UTF_8));
                String line = reader.readLine();
                if (line == null) throw new IllegalStateException("Empty status");
                JSONObject obj = new JSONObject(line);
                int port = obj.optInt("wifiPort", 27190);
                String pin = obj.optString("pin", "482910");
                boolean connected = obj.optBoolean("connected", false);
                String client = obj.optString("client", "");
                int w = obj.optInt("width", 0);
                int h = obj.optInt("height", 0);

                mainHandler.post(() -> {
                    statusPill.setText(connected ? "CONNECTED (" + client + ")" : "AGENT READY (UHID + WI-FI)");
                    statusPill.setBackground(roundedBox(connected ? "#10B981" : "#0284C7", 14));
                    ipValue.setText(ip + ":" + port);
                    pinValue.setText(pin);
                    hostValue.setText(connected ? client : "Waiting for Windows host...");
                    displayValue.setText(w > 0 ? (w + "x" + h) : "-");
                });
            } catch (Exception e) {
                mainHandler.post(() -> {
                    statusPill.setText("AGENT NOT RUNNING");
                    statusPill.setBackground(roundedBox("#DC2626", 14));
                    ipValue.setText(ip + ":27190");
                    hostValue.setText("Start Wi-Fi Agent via USB on Windows");
                });
            }
        });
    }

    private static String getLocalWifiIp() {
        try {
            for (NetworkInterface nif : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!nif.isUp() || nif.isLoopback()) continue;
                for (InetAddress addr : Collections.list(nif.getInetAddresses())) {
                    if (addr instanceof Inet4Address && !addr.isLoopbackAddress()) {
                        return addr.getHostAddress();
                    }
                }
            }
        } catch (Exception ignored) {
        }
        return "0.0.0.0";
    }

    private GradientDrawable roundedBox(String hex, int radiusDp) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(Color.parseColor(hex));
        d.setCornerRadius(dp(radiusDp));
        return d;
    }

    private int dp(int v) {
        return Math.round(TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v, getResources().getDisplayMetrics()));
    }
}
