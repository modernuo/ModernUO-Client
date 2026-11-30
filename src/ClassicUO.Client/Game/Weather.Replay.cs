// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
namespace ClassicUO.Game;

internal sealed partial class Weather
{
    internal void WriteReplayState(Replay.ReplayCanonicalBuffer bytes)
    {
        bytes.Value(_timer); bytes.Value(_windTimer); bytes.Value(_lastTick); bytes.Value(_windRecalc);
        bytes.Value(CurrentWeather.HasValue); if (CurrentWeather.HasValue) bytes.Value((int)CurrentWeather.Value);
        bytes.Value((int)Type); bytes.Value(Count); bytes.Value(ScaledCount); bytes.Value(CurrentCount); bytes.Value(Temperature); bytes.Value(Wind);
        for (int i = 0; i < CurrentCount; i++)
        {
            ref var effect = ref _effects[i];
            bytes.Value(effect.SpeedX); bytes.Value(effect.SpeedY); bytes.Value(effect.X); bytes.Value(effect.Y);
            bytes.Value(effect.ScaleRatio); bytes.Value(effect.SpeedAngle); bytes.Value(effect.SpeedMagnitude); bytes.Value(effect.ID);
        }
    }
}
#endif
