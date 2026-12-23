"""Writes src/BlueDrive.Infrastructure/Media/PictureLabels.bin: one vector per line of PictureLabels.txt (half floats, length 1), from the
text half of SigLIP 2 (google/siglip2-base-patch16-224, Apache-2.0). Run again after changing PictureLabels.txt.

pip install onnxruntime==1.32.0 tokenizers==0.22.1 numpy
python scripts/picture-labels.py <folder with text_model.onnx and tokenizer.json of onnx-community/siglip2-base-patch16-224-ONNX>
"""
import os
import sys

import numpy as np
import onnxruntime
from tokenizers import Tokenizer

MEDIA = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'BlueDrive.Infrastructure', 'Media')
with open(os.path.join(MEDIA, 'PictureLabels.txt'), encoding='utf8') as f:
    prompts = [line.rstrip('\n').split('|')[4] for line in f if line.strip() and not line.startswith('#')]
tokenizer = Tokenizer.from_file(os.path.join(sys.argv[1], 'tokenizer.json'))
ids = [tokenizer.encode(f'this is a photo of {p.lower()}.').ids for p in prompts]
ids = np.array([i + [0] * (64 - len(i)) for i in ids], np.int64)
model = onnxruntime.InferenceSession(os.path.join(sys.argv[1], 'text_model.onnx'), providers=['CPUExecutionProvider'])
vectors = np.concatenate([model.run(['pooler_output'], {'input_ids': ids[i:i + 16]})[0] for i in range(0, len(ids), 16)])
vectors /= np.linalg.norm(vectors, axis=1, keepdims=True)
vectors.astype('<f2').tofile(os.path.join(MEDIA, 'PictureLabels.bin'))
print(vectors.shape)
