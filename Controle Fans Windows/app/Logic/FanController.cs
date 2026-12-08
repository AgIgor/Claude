namespace FanControl.Logic;

/// <summary>Estado de uma fan entre um ciclo e outro (histerese e rampa).</summary>
public sealed class FanState
{
    public double EffectiveTemp = double.NaN;
    public double Duty = double.NaN;
}

public static class FanController
{
    /// <summary>Interpolacao linear da curva; fora das pontas usa o valor da ponta.</summary>
    public static double Evaluate(IReadOnlyList<CurvePoint> curve, double temp)
    {
        if (curve.Count == 0) return 100;
        var pts = curve.OrderBy(p => p.Temp).ToList();
        if (temp <= pts[0].Temp) return pts[0].Duty;
        if (temp >= pts[^1].Temp) return pts[^1].Duty;
        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            if (temp <= b.Temp)
            {
                if (b.Temp - a.Temp < 1e-6) return b.Duty;
                return a.Duty + (temp - a.Temp) * (b.Duty - a.Duty) / (b.Temp - a.Temp);
            }
        }
        return pts[^1].Duty;
    }

    /// <summary>
    /// Calcula o duty (0..100) de uma fan.
    /// temp = NaN (sensor indisponivel) leva a fan a 100%.
    /// </summary>
    public static int Compute(FanConfig cfg, FanState st, double temp, double dtSeconds, bool critical)
    {
        double target;
        if (critical)
        {
            target = 100;
        }
        else if (cfg.Mode == FanMode.Fixed)
        {
            target = cfg.FixedDuty;
        }
        else if (double.IsNaN(temp))
        {
            target = 100;
        }
        else
        {
            // Histerese: sobe na hora, so desce quando cair 'Hysteresis' graus
            if (double.IsNaN(st.EffectiveTemp) || temp > st.EffectiveTemp)
                st.EffectiveTemp = temp;
            else if (temp < st.EffectiveTemp - cfg.Hysteresis)
                st.EffectiveTemp = temp + cfg.Hysteresis;

            target = Evaluate(cfg.Curve, st.EffectiveTemp);
            if (target < cfg.MinDuty)
                target = cfg.StopBelowMin ? 0 : cfg.MinDuty;
        }
        target = Math.Clamp(target, 0, 100);

        // Rampa: limita a variacao por segundo (exceto em modo critico)
        if (double.IsNaN(st.Duty) || critical || cfg.Mode == FanMode.Fixed)
        {
            st.Duty = target;
        }
        else if (target > st.Duty)
        {
            st.Duty = Math.Min(target, st.Duty + cfg.RampUp * dtSeconds);
        }
        else
        {
            st.Duty = Math.Max(target, st.Duty - cfg.RampDown * dtSeconds);
        }

        // Entre 0 e o minimo a fan nao gira direito: pula direto para um dos dois
        if (st.Duty > 0 && st.Duty < cfg.MinDuty)
            st.Duty = target >= cfg.MinDuty ? cfg.MinDuty : target;

        return (int)Math.Round(st.Duty);
    }
}
