package dev.linkerist.devoptions;

import android.Manifest;
import android.content.Context;
import android.content.pm.PackageManager;
import android.os.Build;

import org.bouncycastle.asn1.x500.X500Name;
import org.bouncycastle.cert.jcajce.JcaX509CertificateConverter;
import org.bouncycastle.cert.jcajce.JcaX509v3CertificateBuilder;
import org.bouncycastle.operator.jcajce.JcaContentSignerBuilder;

import java.math.BigInteger;
import java.security.KeyPairGenerator;
import java.security.PrivateKey;
import java.security.SecureRandom;
import java.security.cert.Certificate;
import java.util.Date;
import java.util.concurrent.TimeUnit;

import io.github.muntashirakon.adb.AbsAdbConnectionManager;

final class LocalPermissionGrant extends AbsAdbConnectionManager {
    private static final String LOOPBACK = "127.0.0.1";
    private static final String DEVICE_NAME = "DeveloperOptionsSwitch";

    private final PrivateKey privateKey;
    private final Certificate certificate;

    static boolean isGranted(Context context) {
        return context.checkSelfPermission(Manifest.permission.WRITE_SECURE_SETTINGS)
                == PackageManager.PERMISSION_GRANTED;
    }

    private LocalPermissionGrant() throws Exception {
        var random = new SecureRandom();
        var generator = KeyPairGenerator.getInstance("RSA");
        generator.initialize(2048, random);
        var keys = generator.generateKeyPair();
        privateKey = keys.getPrivate();
        var subject = new X500Name("CN=" + DEVICE_NAME);
        long now = System.currentTimeMillis();
        var unsigned = new JcaX509v3CertificateBuilder(subject,
                new BigInteger(128, random).setBit(127),
                new Date(now - TimeUnit.MINUTES.toMillis(5)),
                new Date(now + TimeUnit.HOURS.toMillis(1)), subject, keys.getPublic());
        var signer = new JcaContentSignerBuilder("SHA256withRSA").build(privateKey);
        certificate = new JcaX509CertificateConverter().getCertificate(unsigned.build(signer));
        setApi(Build.VERSION.SDK_INT);
        setTimeout(8, TimeUnit.SECONDS);
        setThrowOnUnauthorised(true);
    }

    static String grant(Context context, PairingInput input) throws Exception {
        try (var client = new LocalPermissionGrant()) {
            try {
                if (!client.pair(LOOPBACK, input.pairingPort(), input.code())) {
                    return "Pairing failed. Open a new pairing code in Settings and try again.";
                }
            } catch (Exception failure) {
                return "Pairing failed. Keep the pairing dialog open and enter its new port and code.";
            }

            try {
                if (!client.connect(LOOPBACK, input.connectionPort())) {
                    return "Could not connect. Use the port on the main Wireless debugging screen.";
                }
            } catch (Exception failure) {
                return "Could not connect. Use the port on the main Wireless debugging screen.";
            }

            String command = "shell:pm grant " + context.getPackageName()
                    + " " + Manifest.permission.WRITE_SECURE_SETTINGS;
            try (var stream = client.openStream(command)) {
                // Check the granted permission directly, including when the shell returns no text.
                for (int attempt = 0; attempt < 40; attempt++) {
                    if (isGranted(context)) return null;
                    Thread.sleep(100);
                }
            }
            return "Android did not grant the permission. Your phone may have a separate USB debugging (Security settings) option.";
        }
    }

    @Override protected PrivateKey getPrivateKey() { return privateKey; }
    @Override protected Certificate getCertificate() { return certificate; }
    @Override protected String getDeviceName() { return DEVICE_NAME; }
}
