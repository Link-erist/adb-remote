package dev.linkerist.devoptions;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertThrows;

import org.junit.Test;

public final class PairingInputTest {
    @Test
    public void acceptsDistinctPortsAndPreservesLeadingZerosInCode() {
        var input = PairingInput.parse(" 39153 ", "42517", "004218");
        assertEquals(39153, input.connectionPort());
        assertEquals(42517, input.pairingPort());
        assertEquals("004218", input.code());
    }

    @Test
    public void rejectsIdenticalPorts() {
        assertThrows(IllegalArgumentException.class,
                () -> PairingInput.parse("42000", "42000", "123456"));
    }

    @Test
    public void rejectsPortsOutsideTcpRangeAndNonNumericInputs() {
        for (String invalid : new String[] {"0", "65536", "", "1;2", "192.168.1.30:42000"}) {
            assertThrows(IllegalArgumentException.class,
                    () -> PairingInput.parse(invalid, "42517", "123456"));
        }
    }

    @Test
    public void rejectsInvalidCodes() {
        for (String invalid : new String[] {"12345", "1234567", "12345x"}) {
            assertThrows(IllegalArgumentException.class,
                    () -> PairingInput.parse("39153", "42517", invalid));
        }
    }
}
