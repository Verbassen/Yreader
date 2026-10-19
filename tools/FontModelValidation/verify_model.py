"""Development only: pinned official transforms, metadata, synthetic known-font probes.
Run with bundled Python and PYTHONPATH=.tools/model-python. Never reads desktop images.
"""
import ast
import csv
import hashlib
import json
import time
from pathlib import Path
import cv2
import numpy as np
import onnxruntime as ort
import yaml
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
MODEL = ROOT / 'models/font-classify'
OUT = ROOT / 'artifacts/qa/font-model-0.1.57'
OUT.mkdir(parents=True, exist_ok=True)

# Execute only the two unmodified transform classes from pinned upstream train.py.
tree = ast.parse((HERE / 'upstream/train.py').read_text(encoding='utf-8'))
classes = ast.Module(body=[n for n in tree.body if isinstance(n, ast.ClassDef)
                          and n.name in ('CutMax', 'ResizeWithPad')], type_ignores=[])
scope = dict(np=np, cv2=cv2, Tuple=tuple)
exec(compile(classes, 'pinned-upstream-transforms', 'exec'), scope)
config = yaml.safe_load((MODEL / 'model_config.yaml').read_text())
mapping = yaml.safe_load((MODEL / 'fonts_mapping.yaml').read_text())
with (HERE / 'upstream/google_fonts_mapping.tsv').open(encoding='utf-8') as f:
    rows = {r['filename']: r for r in csv.DictReader(f, delimiter='\t')}
assert len(config['classnames']) == config['classes'] == 3473
assert set(config['classnames']) <= mapping.keys()
missing_mapping = sorted(set(config['classnames']) - rows.keys())
# Current official TSV omits 110 model classes. Resolve only uniquely matching
# verified family spellings; leave any unresolved identity visibly unavailable.
def label(n):
    row = rows.get(n)
    base = n.split('[')[0].split('-')[0].lower()
    families = {r['family'] for r in rows.values() if ''.join(c for c in r['family'] if c.isalnum()).lower()==base}
    family = row['family'] if row else next(iter(families)) if len(families)==1 else ''
    return dict(ClassName=n, FileName=mapping[n], Family=family,
                Variant=row['variant'] if row else n[len(n.split('-')[0])+1:] if '-' in n else 'variable',
                MappingSource='official-tsv' if row else 'unique-family-spelling' if family else 'unresolved')
labels = [label(n) for n in config['classnames']]
(MODEL / 'labels.json').write_text(json.dumps(labels, ensure_ascii=False, indent=2), encoding='utf-8')

def transform(rgb):
    rgb = scope['ResizeWithPad']((config['size'], config['size']))(scope['CutMax'](1024)(rgb))
    # Albumentations standard normalization uses float32 scale and reciprocal std.
    normalized = (rgb.astype(np.float32) - np.array([.485,.456,.406],np.float32)*255) * (1/(np.array([.229,.224,.225],np.float32)*255))
    return normalized.transpose(2,0,1)[None].copy()

opts = ort.SessionOptions()
opts.intra_op_num_threads = 2
opts.inter_op_num_threads = 1
opts.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
t = time.perf_counter()
session = ort.InferenceSession(str(MODEL/'model.onnx'), sess_options=opts, providers=['CPUExecutionProvider'])
result = dict(revision=json.loads((HERE/'upstream/hf-revision.json').read_text())['sha'],
              loadMs=(time.perf_counter()-t)*1000, runtime=ort.__version__,
              inputs=[dict(name=x.name,type=x.type,shape=x.shape) for x in session.get_inputs()],
              outputs=[dict(name=x.name,type=x.type,shape=x.shape) for x in session.get_outputs()],
              classes=len(labels), mappingCount=len(mapping), missingOfficialTsv=missing_mapping,
              unresolvedFamilies=[l['ClassName'] for l in labels if not l['Family']], samples=[])

specs = [('ABeeZee-Regular','ABeeZee-Regular.ttf','The quick brown fox jumps over the lazy dog'),
         ('Pacifico-Regular','Pacifico-Regular.ttf','The quick brown fox jumps over the lazy dog'),
         ('NotoSansSC[wght]','NotoSansSC.ttf','春天的阳光落在窗前阅读让生活更加美好'),
         ('NotoSerifSC[wght]','NotoSerifSC.ttf','春天的阳光落在窗前阅读让生活更加美好'),
         ('ZCOOLXiaoWei-Regular','ZCOOLXiaoWei-Regular.ttf','春天的阳光落在窗前阅读让生活更加美好'),
         ('SimSun','C:/Windows/Fonts/simsun.ttc','春天的阳光落在窗前阅读让生活更加美好'),
         ('Microsoft YaHei','C:/Windows/Fonts/msyh.ttc','春天的阳光落在窗前阅读让生活更加美好')]
for name, file, text in specs:
    path = Path(file) if ':' in file else HERE/'fonts'/file
    if not path.exists(): continue
    for size, text in [(24,text), (48,text), (36,text[:6]), (36,text.split(' ')[0] if ' ' in text else text[:4])]:
        font = ImageFont.truetype(str(path), size)
        if name.startswith('Noto') and hasattr(font,'set_variation_by_axes'):
            font.set_variation_by_axes([400])
        box = font.getbbox(text)
        im = Image.new('RGB', (box[2]-box[0]+12,box[3]-box[1]+12), 'white')
        ImageDraw.Draw(im).text((6-box[0],6-box[1]), text, font=font, fill='black')
        stem = name.replace('[wght]','') + '-' + str(size) + '-' + str(len(text))
        im.save(OUT/(stem+'.png'))
        tensor = transform(np.array(im))
        tensor.astype('<f4').tofile(OUT/(stem+'.python-input.f32'))
        t = time.perf_counter()
        logits = session.run(None, {'input':tensor})[0][0]
        elapsed = (time.perf_counter()-t)*1000
        logits.astype('<f4').tofile(OUT/(stem+'.python-logits.f32'))
        top = np.argsort(logits)[-3:][::-1].tolist()
        result['samples'].append(dict(id=stem, expected=name, text=text, fontSize=size, image=str(OUT/(stem+'.png')),
            inLibrary=name in config['classnames'], inferenceMs=elapsed,
            top3=[labels[i]['ClassName'] for i in top], top1Hit=labels[top[0]]['ClassName']==name,
            top3Hit=any(labels[i]['ClassName']==name for i in top)))
result['sha256']={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in MODEL.iterdir() if p.is_file()}
(OUT/'python-results.json').write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
print(json.dumps(result, ensure_ascii=False, indent=2))
