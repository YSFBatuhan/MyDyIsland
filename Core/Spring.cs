namespace MyDyIsland.Core;

/// <summary>
/// iOS'taki gibi iki sayıyla tarif edilen yay: response (saniye, küçüldükçe hızlanır) ve damping (1 = sekmez, küçüldükçe seker).
/// Hedef yolun ortasında değişirse hız korunur; hareket bu yüzden hiç kesilmez.
/// </summary>
public sealed class Spring(double value, double response, double damping, double restDistance = 0.001)
{
    private double _response = response, _damping = damping;

    public double Value { get; private set; } = value;
    public double Velocity { get; private set; }
    public double Target { get; private set; } = value;
    public bool AtRest => Value == Target && Velocity == 0;

    public void To(double target, double? response = null, double? damping = null)
    {
        Target = target;
        _response = response ?? _response;
        _damping = damping ?? _damping;
    }

    public void Snap(double value) => (Value, Target, Velocity) = (value, value, 0);

    /// <summary>Hedefi değiştirmeden iter; titreme ve nabız gibi hareketler için.</summary>
    public void Push(double velocity) => Velocity += velocity;

    /// <summary>Denklemin kesin çözümüyle ilerler; kare atlansa bile taşmaz ve kare hızından bağımsızdır.</summary>
    public void Step(double seconds)
    {
        if (AtRest) return;
        var omega = 2 * Math.PI / _response;
        var x = Value - Target;
        var v = Velocity;
        double newX, newV;
        if (_damping < 1)
        {
            var decay = _damping * omega;
            var wd = omega * Math.Sqrt(1 - _damping * _damping);
            var (sin, cos) = Math.SinCos(wd * seconds);
            var e = Math.Exp(-decay * seconds);
            var b = (v + decay * x) / wd;
            newX = e * (x * cos + b * sin);
            newV = e * (v * cos - (decay * b + wd * x) * sin);
        }
        else
        {
            var e = Math.Exp(-omega * seconds);
            var b = v + omega * x;
            newX = e * (x + b * seconds);
            newV = e * (v - omega * b * seconds);
        }

        if (Math.Abs(newX) < restDistance && Math.Abs(newV) < restDistance * 20) (Value, Velocity) = (Target, 0);
        else (Value, Velocity) = (Target + newX, newV);
    }
}
