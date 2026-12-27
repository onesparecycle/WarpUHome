# Offline bitrate advisor

Use a complete local Auto Lab series. The advisor reads plan.json, comparison.json and six numbered metrics.json records, including Wii U stream summary metrics when supplied on each measure command. One aggregate report cannot recover the order of the three paced observations. Missing, stale or inconsistent inputs return unknown. Decoder benchmark CSVs and modeled link outcomes cannot establish a bitrate recommendation.

```powershell
py -3.13 tools/warpu_lab/advisor.py C:\Lab\gamepad01 --mode auto
py -3.13 tools/warpu_lab/advisor.py C:\Lab\gamepad01 --mode latency
py -3.13 tools/warpu_lab/advisor.py C:\Lab\gamepad01 --mode quality
```

This optional tool never changes settings or contacts the client. The recommendations are hypotheses to test by changing only the video bitrate. Hold the audio, input, decoder, network and game scene constant. On Wii U switching whole calibration presets also changes polling and audio, which would confound this experiment. Keep the original Auto Lab profile unchanged. A manual new bitrate needs separate validation because standard comparison runs enforce their original profile rate.

## Decision rule

Evidence is the three WarpU observations in chronological order, trials 2, 3 and 6. The baseline, matching trial settings and paired differences are cross-checked. A recommendation describes the observed WarpU profile and does not award a win over upstream.

- A decoder error or a worst window with p95 decode at or above 16.67 ms suppresses advice. Check decoder behavior first. More than three unmatched optical IDs also suppress advice.
- A rough GamePad Live run has p95 gap of at least 25 ms, under 59 fps, or two or more gaps of 50 ms or longer. Latency mode is more sensitive at 22 ms. A rough camera run requires at least two longer client holds plus p95 gap of at least one frame plus 1.5 camera steps. An optional Wii U stream summary can also flag at least three drops per minute together with under 59 presented fps.
- Two consecutive rough WarpU runs at the end suggest a manual reduction to 3000 kbps on GamePad or around 15% lower elsewhere. Three steady runs permit a roughly 10% increase in quality mode, except experimental TV 1080. Otherwise steady means hold. Intermediate observations cause no change. This asymmetry is confined to the three measurements. No controller state persists across sessions.
- Steady Live runs require 59.9–60.1 fps, p95 gap at or below 20 ms, no 50 ms gaps and no audio trims. Camera runs allow one camera step of quantization above one frame plus rounding tolerance, without misses or longer holds. When present, stream summaries must have zero drops and at least 59.9 presented fps.

These are uncalibrated thresholds. Optical trials are short. A gap does not prove congestion. Stable timing does not measure spare capacity or visual quality. Verify any change with fresh client observations and optical testing. Actual input latency needs a separate input marker.
