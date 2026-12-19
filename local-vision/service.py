"""SmartPhotoHub offline CPU service: ViT–GPT2 captions and YOLOX–Nano COCO tags."""
from __future__ import annotations

import argparse
import hashlib
import io
import json
import math
import os
import shutil
import tempfile
import warnings
from concurrent.futures import ThreadPoolExecutor
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from urllib.request import Request, urlopen

ROOT = Path(__file__).resolve().parent
CACHE = Path(os.environ.get("SMARTPHOTO_MODEL_DIR", Path.home() / ".cache" / "SmartPhotoHub"))
MAX_BYTES = 10 * 1024 * 1024
MAX_PIXELS = 20_000_000
CLASSES = ("person,bicycle,car,motorcycle,airplane,bus,train,truck,boat,traffic light,"
           "fire hydrant,stop sign,parking meter,bench,bird,cat,dog,horse,sheep,cow,elephant,"
           "bear,zebra,giraffe,backpack,umbrella,handbag,tie,suitcase,frisbee,skis,snowboard,"
           "sports ball,kite,baseball bat,baseball glove,skateboard,surfboard,tennis racket,"
           "bottle,wine glass,cup,fork,knife,spoon,bowl,banana,apple,sandwich,orange,"
           "broccoli,carrot,hot dog,pizza,donut,cake,chair,couch,potted plant,bed,dining table,"
           "toilet,tv,laptop,mouse,remote,keyboard,cell phone,microwave,oven,toaster,sink,"
           "refrigerator,book,clock,vase,scissors,teddy bear,hair drier,toothbrush").split(",")


def validate_file(path, expected):
    if not path.is_file():
        return False
    with path.open("rb") as src:
        return hashlib.file_digest(src, "sha256").hexdigest() == expected


def get_models(download):
    manifest = json.loads((ROOT / "models.json").read_text(encoding="utf8"))
    if download:
        CACHE.mkdir(parents=True, exist_ok=True)

    def one(entry):
        name, item = entry
        path = CACHE / name
        if validate_file(path, item["sha256"]):
            return
        if not download:
            raise RuntimeError(f"{name} is missing or corrupt; run --setup")
        print(f"Downloading and verifying {name}...", flush=True)
        with tempfile.NamedTemporaryFile(dir=CACHE, delete=False) as output:
            temporary = Path(output.name)
            try:
                with urlopen(Request(item["url"], headers={"User-Agent": "SmartPhotoHub classroom"}), timeout=90) as response:
                    shutil.copyfileobj(response, output, 1024 * 1024)
                output.flush()
                if not validate_file(temporary, item["sha256"]):
                    raise RuntimeError(f"Model integrity check failed: {name}")
            except BaseException:
                output.close()
                temporary.unlink(missing_ok=True)
                raise
        temporary.replace(path)

    with ThreadPoolExecutor(max_workers=3) as pool:
        list(pool.map(one, manifest.items()))


def open_photo(data):
    from PIL import Image, ImageOps, UnidentifiedImageError

    with warnings.catch_warnings():
        warnings.simplefilter("error", Image.DecompressionBombWarning)
        try:
            with Image.open(io.BytesIO(data), formats=("JPEG", "PNG", "WEBP")) as image:
                if image.width * image.height > MAX_PIXELS or getattr(image, "n_frames", 1) != 1:
                    raise ValueError("Unsupported image dimensions or animated input.")
                return ImageOps.exif_transpose(image).convert("RGB")
        except (UnidentifiedImageError, OSError, SyntaxError, Image.DecompressionBombWarning,
                Image.DecompressionBombError) as exc:
            raise ValueError("Invalid JPEG, PNG, or WEBP image.") from exc


class Vision:
    def __init__(self):
        import numpy as np
        import onnxruntime as ort
        from tokenizers import Tokenizer

        self.np = np
        options = ort.SessionOptions()
        options.intra_op_num_threads = max(1, min(4, os.cpu_count() or 1))
        options.inter_op_num_threads = 1

        def session(name):
            return ort.InferenceSession(str(CACHE / name), sess_options=options,
                                        providers=["CPUExecutionProvider"])

        self.detect = session("yolox_nano.onnx")
        self.encoder = session("encoder_model_quantized.onnx")
        self.decoder = session("decoder_model_quantized.onnx")
        self.tokenizer = Tokenizer.from_file(str(CACHE / "tokenizer.json"))
        self.preprocess = json.loads((CACHE / "preprocessor_config.json").read_text(encoding="utf8"))
        self.generation = json.loads((CACHE / "generation_config.json").read_text(encoding="utf8"))

    def caption(self, image):
        from PIL import Image

        np = self.np
        cfg = self.preprocess
        size = cfg["size"]
        px = np.asarray(image.resize((size["width"], size["height"]), Image.Resampling.BILINEAR),
                        dtype=np.float32)
        px *= cfg["rescale_factor"]
        px -= np.array(cfg["image_mean"], dtype=np.float32)
        px /= np.array(cfg["image_std"], dtype=np.float32)
        tensor = np.ascontiguousarray(px.transpose(2, 0, 1)[None, ...])
        state = self.encoder.run(None, {self.encoder.get_inputs()[0].name: tensor})[0]
        start = self.generation["decoder_start_token_id"]
        stop = self.generation["eos_token_id"]
        # Four beams balance reliability on the small decoder with CPU latency.
        max_tokens = 28
        beams = [(0.0, [start])]
        finished = []
        for step in range(max_tokens):
            sequence = np.array([ids for _, ids in beams], dtype=np.int64)
            context = np.repeat(state, len(beams), axis=0)
            logits = self.decoder.run(["logits"], {
                "input_ids": sequence, "encoder_hidden_states": context
            })[0][:, -1]
            candidates = []
            for (running_score, ids), row in zip(beams, logits):
                peak = float(np.max(row))
                log_normalizer = peak + float(np.log(np.exp(row - peak).sum()))
                trigrams = set(zip(ids, ids[1:], ids[2:]))
                for token in np.argpartition(row, -6)[-6:]:
                    token = int(token)
                    score = running_score + float(row[token]) - log_normalizer
                    if token == stop:
                        if step >= 3:
                            finished.append((score / ((len(ids) - 1) ** 0.8), ids))
                    elif tuple(ids[-2:] + [token]) not in trigrams:
                        candidates.append((score, ids + [token]))
            beams = sorted(candidates, reverse=True)[:4]
            # A running score can only decrease. The maximum allowed output
            # length gives an upper bound on its future normalized score.
            if not beams or (len(finished) >= 8 and max(finished)[0] > beams[0][0] / max_tokens**0.8):
                break
        options = finished or [(score / max(1, len(ids) - 1)**0.8, ids) for score, ids in beams]
        if not options:
            return ""
        _, best = max(options)
        caption = " ".join(self.tokenizer.decode(best[1:], skip_special_tokens=True).split())
        if not caption:
            return ""
        return caption[0].upper() + caption[1:] + ("" if caption.endswith((".", "!", "?")) else ".")

    def tags(self, image):
        from PIL import Image

        np = self.np
        ratio = min(416 / image.width, 416 / image.height)
        width, height = max(1, int(image.width * ratio)), max(1, int(image.height * ratio))
        resized = np.asarray(image.resize((width, height), Image.Resampling.BILINEAR))
        padded = np.full((416, 416, 3), 114, dtype=np.float32)
        padded[:height, :width, :] = resized[..., ::-1]  # YOLOX's BGR input, 0 to 255
        batch = np.ascontiguousarray(padded.transpose(2, 0, 1)[None, ...])
        result = self.detect.run(None, {self.detect.get_inputs()[0].name: batch})[0][0]
        # YOLOX emits box/objectness/class values per anchor. The best eligible
        # anchor per class is sufficient for photo-level tags (no box counting).
        scores = result[:, 4:5] * result[:, 5:]
        anchor_class = np.argmax(scores, axis=1)
        anchor_confidence = np.max(scores, axis=1)
        max_by_class = {}
        for i, value in zip(anchor_class, anchor_confidence):
            probability = float(value)
            if math.isfinite(probability) and 0.25 <= probability <= 1.0:
                max_by_class[int(i)] = max(max_by_class.get(int(i), 0), probability)
        chosen = sorted(max_by_class.items(), key=lambda item: (-item[1], item[0]))[:8]
        return [{"name": CLASSES[index], "confidence": round(confidence, 4)} for index, confidence in chosen]

    def analyze(self, data):
        image = open_photo(data)
        description = self.caption(image)
        tags = self.tags(image)
        if not description:
            description = ("Detected objects: " + ", ".join(x["name"] for x in tags) + "."
                           if tags else "The local models could not describe this image.")
        return {"description": description, "descriptionConfidence": None, "tags": tags, "provider": "Local"}


class Handler(BaseHTTPRequestHandler):
    def setup(self):
        super().setup()
        self.connection.settimeout(20)

    def log_message(self, *_):
        pass

    def send_json(self, status, response):
        data = json.dumps(response, allow_nan=False).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        if self.path == "/health":
            self.send_json(200, {"status": "ok", "provider": "Local"})
        else:
            self.send_json(404, {"error": "Not found."})

    def do_POST(self):
        if self.path != "/analyze":
            self.send_json(404, {"error": "Not found."})
            return
        if self.headers.get_content_type() != "application/octet-stream":
            self.send_json(415, {"error": "Use application/octet-stream."})
            return
        try:
            length = int(self.headers.get("Content-Length", "0"))
            if length > MAX_BYTES:
                self.send_json(413, {"error": "Image is larger than 10 MiB."})
                return
            if length <= 0:
                raise ValueError("Image is empty.")
            data = self.rfile.read(length)
            if len(data) != length:
                raise ValueError("Incomplete image.")
            result = self.server.vision.analyze(data)
        except ValueError as exc:
            self.send_json(400, {"error": str(exc)})
        except (ConnectionError, TimeoutError):
            return
        except Exception as exc:
            print(f"Local model error: {type(exc).__name__}", flush=True)
            self.send_json(503, {"error": "Local analysis failed."})
        else:
            try:
                self.send_json(200, result)
            except (ConnectionError, TimeoutError):
                pass


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--setup", action="store_true")
    mode.add_argument("--serve", action="store_true")
    parser.add_argument("--port", type=int, default=8768)
    args = parser.parse_args()
    get_models(args.setup)
    if args.setup:
        print("SmartPhotoHub offline model files are ready.", flush=True)
    else:
        vision = Vision()
        with HTTPServer(("127.0.0.1", args.port), Handler) as server:
            server.vision = vision
            print(f"SmartPhotoHub local vision: http://127.0.0.1:{args.port}", flush=True)
            try:
                server.serve_forever()
            except KeyboardInterrupt:
                pass
