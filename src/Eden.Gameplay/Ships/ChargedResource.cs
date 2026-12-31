namespace Eden.Gameplay.Ships;

public static class ChargedResource
{
    // Build 3662168 godma.CreateChargedAttribute divides the catalog recharge
    // duration by five before evaluating GetChargeValue's exponential curve.
    private const double RechargeTimeScale = 5;

    public static double TimeConstant(double rechargeMilliseconds) => rechargeMilliseconds / RechargeTimeScale;

    public static double Resize(double value, double oldCapacity, double newCapacity) =>
        oldCapacity > 0 ? Math.Clamp(value / oldCapacity, 0, 1) * newCapacity : 0;

    // Build 3662168 mission structures such as the Guristas Tower (64153) have capacity but no recharge attribute.
    // Keep the last shield balance across hits and observer reads. Capacitors retain their own fallback.
    public static double RechargedShield(double charge, double capacity, double rechargeMilliseconds, double elapsedMilliseconds) =>
        rechargeMilliseconds > 0
            ? Recharged(charge, capacity, rechargeMilliseconds, elapsedMilliseconds)
            : Math.Clamp(charge, 0, Math.Max(0, capacity));

    public static double Recharged(double charge, double capacity, double rechargeMilliseconds, double elapsedMilliseconds)
    {
        if (capacity <= 0)
        {
            return 0;
        }
        if (rechargeMilliseconds <= 0)
        {
            return capacity;
        }
        if (elapsedMilliseconds <= 0)
        {
            // Re-evaluating the exponential at zero introduces rounding drift.
            // Preserve exact same-tick balances, including nosferatu's GJ comparison.
            return Math.Clamp(charge, 0, capacity);
        }
        double fraction = Math.Clamp(charge / capacity, 0, 1);
        double root = 1 + (Math.Sqrt(fraction) - 1) * Math.Exp(-Math.Max(0, elapsedMilliseconds) / TimeConstant(rechargeMilliseconds));
        return capacity * root * root;
    }
}
