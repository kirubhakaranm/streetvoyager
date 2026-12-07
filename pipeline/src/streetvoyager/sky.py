"""A full 360-degree sky from a partially trained equirectangular sky (e.g. Street Gaussians' sky_latlong.png).

Untrained parts of such panoramas are flat white. We keep the colours that were actually seen and build a
smooth zenith -> horizon gradient over the whole sphere, with neutral ground below the horizon.
"""

from __future__ import annotations

from pathlib import Path

import numpy as np
from PIL import Image


def fill_sky(
    src: str | Path,
    dst: str | Path,
    *,
    size: tuple[int, int] = (2048, 1024),
    ground: tuple[int, int, int] = (118, 112, 104),
    white_threshold: int = 245,
) -> dict:
    img = np.asarray(Image.open(src).convert("RGB")).astype(float)
    seen = img.min(axis=2) <= white_threshold
    rows = [r for r in range(img.shape[0]) if seen[r].sum() > 20]
    med = {r: np.median(img[r][seen[r]], axis=0) for r in rows}
    sky_rows = [r for r in rows if med[r][2] > med[r][0] + 40]  # clearly blue rows
    if len(sky_rows) < 2:
        raise ValueError("no trained sky found in the panorama")
    zenith = np.mean([med[r] for r in sky_rows[:40]], axis=0)
    horizon = np.mean([med[r] for r in sky_rows[-40:]], axis=0)

    w, h = size
    elev = (0.5 - (np.arange(h) + 0.5) / h) * 180  # degrees above the horizon
    t = np.clip(elev / 90, 0, 1) ** 0.6
    col = horizon[None] * (1 - t[:, None]) + zenith[None] * t[:, None]
    g = np.clip(-elev / 6, 0, 1)
    col = col * (1 - g[:, None]) + np.array(ground, float)[None] * g[:, None]
    Image.fromarray(np.repeat(col[:, None, :], w, axis=1).clip(0, 255).astype(np.uint8)).save(dst)
    return {
        "trained_fraction": float(seen.mean()),
        "zenith": zenith.round().tolist(),
        "horizon": horizon.round().tolist(),
    }


def gradient_sky(
    dst: str | Path,
    zenith,
    horizon,
    *,
    size: tuple[int, int] = (2048, 1024),
    ground: tuple[int, int, int] = (118, 112, 104),
) -> None:
    """Plain zenith -> horizon gradient with neutral ground below the horizon (Unity Skybox/Panoramic layout)."""
    w, h = size
    elev = (0.5 - (np.arange(h) + 0.5) / h) * 180
    t = np.clip(elev / 90, 0, 1) ** 0.6
    col = np.array(horizon, float)[None] * (1 - t[:, None]) + np.array(zenith, float)[None] * t[:, None]
    g = np.clip(-elev / 6, 0, 1)
    col = col * (1 - g[:, None]) + np.array(ground, float)[None] * g[:, None]
    Image.fromarray(np.repeat(col[:, None, :], w, axis=1).clip(0, 255).astype(np.uint8)).save(dst)


def sky_from_env_map(src: str | Path, dst: str | Path, **kw) -> dict:
    """A learned environment map (e.g. DriveStudio / OmniRe EnvLight exported as lat-long) is NOT a sky: it also
    paints distant scenery and noise into a band around the horizon, and is untrained elsewhere. Keep only its sky
    colours: the brightest, least textured part of the band above the horizon."""
    img = np.asarray(Image.open(src).convert("RGB")).astype(float)
    h = img.shape[0]
    upper = img[: h // 2]
    trained = np.abs(upper - 127.5).sum(2) > 6  # untrained cells keep the 0.5 grey init
    rows = [r for r in range(upper.shape[0]) if trained[r].mean() > 0.3]
    if not rows:
        raise ValueError("no trained rows above the horizon")
    band = upper[rows[0] : rows[-1] + 1][trained[rows[0] : rows[-1] + 1]]
    bright = band[band.mean(1) >= np.percentile(band.mean(1), 70)]  # sky is the bright part
    horizon = np.median(bright, 0)
    zenith = np.clip(horizon * 0.92, 0, 255)  # overcast: a little darker overhead
    gradient_sky(dst, zenith, horizon, **kw)
    return {"zenith": zenith.round().tolist(), "horizon": horizon.round().tolist()}
