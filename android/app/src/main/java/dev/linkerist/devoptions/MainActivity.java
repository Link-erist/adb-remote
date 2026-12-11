package dev.linkerist.devoptions;

import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.database.ContentObserver;
import android.graphics.Color;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.text.InputFilter;
import android.text.InputType;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Switch;
import android.widget.TextView;

import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class MainActivity extends Activity {
    private static final String DEVELOPER_OPTIONS = Settings.Global.DEVELOPMENT_SETTINGS_ENABLED;

    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final ContentObserver settingsObserver = new ContentObserver(new Handler(Looper.getMainLooper())) {
        @Override public void onChange(boolean selfChange) { refreshSwitch(); }
    };

    private LinearLayout controls;
    private LinearLayout setup;
    private EditText connectionPort;
    private EditText pairingPort;
    private EditText pairingCode;
    private Button pairButton;
    private Switch developerSwitch;
    private TextView status;

    @Override
    public void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        var scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.setBackgroundColor(Color.WHITE);
        scroll.setOnApplyWindowInsetsListener((view, insets) -> {
            var edges = insets.getInsets(WindowInsets.Type.systemBars()
                    | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
            view.setPadding(edges.left, edges.top, edges.right, edges.bottom);
            return insets;
        });
        controls = new LinearLayout(this);
        controls.setOrientation(LinearLayout.VERTICAL);
        controls.setPadding(dp(24), dp(24), dp(24), dp(24));
        controls.setFocusableInTouchMode(true);
        scroll.addView(controls);

        developerSwitch = new Switch(this);
        developerSwitch.setText("Developer options");
        developerSwitch.setTextSize(22);
        developerSwitch.setMinHeight(dp(56));
        developerSwitch.setOnClickListener(view -> setDeveloperOptions(developerSwitch.isChecked()));
        controls.addView(developerSwitch);

        setup = new LinearLayout(this);
        setup.setOrientation(LinearLayout.VERTICAL);
        controls.addView(setup);
        var title = text("One-time setup", 22);
        title.setAccessibilityHeading(true);
        setup.addView(title);
        var instructions = text("1. Turn on Wireless debugging and enter the port from its main page.\n"
                + "2. In split screen, tap Pair device with pairing code in Settings.\n"
                + "3. Enter the dialog’s port and code here while it stays open.", 16);
        instructions.setPadding(0, dp(12), 0, dp(8));
        setup.addView(instructions);

        var settingsButton = new Button(this);
        settingsButton.setText("Open developer settings");
        settingsButton.setAllCaps(false);
        settingsButton.setOnClickListener(view -> openDeveloperSettings());
        setup.addView(settingsButton);
        connectionPort = numberField("Wireless debugging port", 5, false);
        pairingPort = numberField("Pairing dialog port", 5, false);
        pairingCode = numberField("Six-digit pairing code", 6, true);

        pairButton = new Button(this);
        pairButton.setText("Pair and grant permission");
        pairButton.setAllCaps(false);
        pairButton.setOnClickListener(view -> pair());
        setup.addView(pairButton);
        pairingCode.setImeOptions(EditorInfo.IME_ACTION_DONE);
        pairingCode.setOnEditorActionListener((view, action, event) -> {
            if (action != EditorInfo.IME_ACTION_DONE) return false;
            pair();
            return true;
        });

        status = text("", 15);
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        status.setPadding(0, dp(8), 0, 0);
        controls.addView(status);

        getContentResolver().registerContentObserver(Settings.Global.getUriFor(DEVELOPER_OPTIONS),
                false, settingsObserver);
        setContentView(scroll);
        var systemBars = getWindow().getInsetsController();
        if (systemBars != null) {
            int lightBars = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS
                    | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
            systemBars.setSystemBarsAppearance(lightBars, lightBars);
        }
        refreshSwitch();
        controls.requestFocus();
    }

    @Override
    protected void onResume() {
        super.onResume();
        refreshSwitch();
    }

    @Override
    protected void onDestroy() {
        getContentResolver().unregisterContentObserver(settingsObserver);
        worker.shutdownNow();
        super.onDestroy();
    }

    private void refreshSwitch() {
        boolean granted = LocalPermissionGrant.isGranted(this);
        setup.setVisibility(granted ? View.GONE : View.VISIBLE);
        developerSwitch.setVisibility(granted ? View.VISIBLE : View.GONE);
        if (granted) developerSwitch.setChecked(isDeveloperOptionsEnabled());
    }

    private boolean isDeveloperOptionsEnabled() {
        return Settings.Global.getInt(getContentResolver(), DEVELOPER_OPTIONS, 0) == 1;
    }

    private void setDeveloperOptions(boolean enabled) {
        boolean changed;
        try {
            changed = Settings.Global.putInt(getContentResolver(), DEVELOPER_OPTIONS, enabled ? 1 : 0)
                    && isDeveloperOptionsEnabled() == enabled;
        } catch (SecurityException denied) {
            changed = false;
        }
        refreshSwitch();
        status.setText(changed ? "" : "Android blocked this change. Check this device’s restrictions.");
    }

    private void pair() {
        if (!pairButton.isEnabled()) return;
        PairingInput input;
        try {
            input = PairingInput.parse(connectionPort.getText().toString(),
                    pairingPort.getText().toString(), pairingCode.getText().toString());
        } catch (IllegalArgumentException invalid) {
            status.setText(invalid.getMessage());
            return;
        }

        pairButton.setEnabled(false);
        pairingCode.getText().clear();
        dismissKeyboard();
        status.setText("Pairing with this phone…");
        worker.execute(() -> {
            String error;
            try {
                error = LocalPermissionGrant.grant(getApplicationContext(), input);
            } catch (Exception | LinkageError failure) {
                error = "Setup could not finish. Open a new pairing code and try again.";
            }
            String result = error;
            runOnUiThread(() -> {
                if (isDestroyed()) return;
                boolean ready = LocalPermissionGrant.isGranted(this);
                refreshSwitch();
                pairButton.setEnabled(true);
                status.setText(ready ? "Setup complete. You can turn Wireless debugging off."
                        : result == null ? "Android did not grant the permission." : result);
            });
        });
    }

    private void openDeveloperSettings() {
        dismissKeyboard();
        var intent = new Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS);
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_LAUNCH_ADJACENT);
        try {
            startActivity(intent);
        } catch (ActivityNotFoundException unavailable) {
            startActivity(new Intent(Settings.ACTION_SETTINGS));
        }
    }

    private void dismissKeyboard() {
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(controls.getWindowToken(), 0);
        controls.requestFocus();
    }

    private EditText numberField(String hint, int length, boolean secret) {
        var field = new EditText(this);
        field.setHint(hint);
        field.setSingleLine(true);
        field.setInputType(InputType.TYPE_CLASS_NUMBER
                | (secret ? InputType.TYPE_NUMBER_VARIATION_PASSWORD : 0));
        field.setFilters(new InputFilter[]{new InputFilter.LengthFilter(length)});
        field.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        setup.addView(field);
        return field;
    }

    private TextView text(String value, int size) {
        var view = new TextView(this);
        view.setText(value);
        view.setTextSize(size);
        return view;
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }
}
