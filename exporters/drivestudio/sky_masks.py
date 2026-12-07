"""Sky masks for a DriveStudio scene folder, in the format its loader expects:
    <scene>/sky_masks/<image name>.png   (255 = sky, 0 = everything else)

DriveStudio's own tool (datasets/tools/extract_masks.py) runs SegFormer-B5 (Cityscapes) through mmcv 1.2.7 and
torch 1.8, which needs a separate old environment. This runs the same model through HuggingFace transformers in
the DriveStudio environment. Cityscapes class 10 = sky, as in their tool.

    python sky_masks.py data/nuscenes/processed_10Hz/mini/006
"""

import argparse
from pathlib import Path

import numpy as np
import torch
from PIL import Image
from transformers import SegformerForSemanticSegmentation, SegformerImageProcessor

MODEL = "nvidia/segformer-b5-finetuned-cityscapes-1024-1024"
SKY = 10


@torch.no_grad()
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("scene_dir")
    ap.add_argument("--batch", type=int, default=8)
    args = ap.parse_args()
    scene = Path(args.scene_dir)
    out = scene / "sky_masks"
    out.mkdir(exist_ok=True)
    images = sorted(p for p in (scene / "images").iterdir() if p.suffix.lower() in (".jpg", ".png"))
    todo = [p for p in images if not (out / f"{p.stem}.png").exists()]
    print(f"{len(images)} images, {len(todo)} to do")

    processor = SegformerImageProcessor.from_pretrained(MODEL)
    model = SegformerForSemanticSegmentation.from_pretrained(MODEL).cuda().eval().half()
    for i in range(0, len(todo), args.batch):
        batch = todo[i : i + args.batch]
        ims = [Image.open(p).convert("RGB") for p in batch]
        inputs = processor(images=ims, return_tensors="pt").to("cuda")
        logits = model(pixel_values=inputs["pixel_values"].half()).logits  # (B, 19, H/4, W/4)
        for p, im, lg in zip(batch, ims, logits):
            lg = torch.nn.functional.interpolate(lg[None].float(), size=(im.height, im.width), mode="bilinear")
            sky = (lg[0].argmax(0) == SKY).cpu().numpy().astype(np.uint8) * 255
            Image.fromarray(sky).save(out / f"{p.stem}.png")
        if (i // args.batch) % 20 == 0:
            print(f"  {min(i + args.batch, len(todo))}/{len(todo)}")
    print(f"-> {out}")


if __name__ == "__main__":
    main()
