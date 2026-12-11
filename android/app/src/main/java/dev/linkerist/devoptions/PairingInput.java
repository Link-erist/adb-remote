package dev.linkerist.devoptions;

record PairingInput(int connectionPort, int pairingPort, String code) {
    static PairingInput parse(String connectionPort, String pairingPort, String code) {
        int connection = parsePort(connectionPort.trim(), "Wireless debugging port");
        int pairing = parsePort(pairingPort.trim(), "Pairing dialog port");
        if (connection == pairing) {
            throw new IllegalArgumentException("Use the two different ports from Settings.");
        }
        String trimmedCode = code.trim();
        if (!trimmedCode.matches("[0-9]{6}")) {
            throw new IllegalArgumentException("Enter the six-digit pairing code.");
        }
        return new PairingInput(connection, pairing, trimmedCode);
    }

    private static int parsePort(String value, String label) {
        if (value.matches("[0-9]{1,5}")) {
            int port = Integer.parseInt(value);
            if (port >= 1 && port <= 65535) return port;
        }
        throw new IllegalArgumentException(label + " must be a number from 1 to 65535.");
    }
}
