"""Compare official fast and slow processors; never changes the exported network."""
import json,sys,time
from pathlib import Path
import torch,numpy as np
from PIL import Image
from transformers import Siglip2ImageProcessorFast
ROOT=Path(__file__).resolve().parents[2]
UP=Path(__file__).resolve().parent/'upstream'
OUT=ROOT/'artifacts/qa/fontid-0.1.58'
sys.path.insert(0,str(UP))
from modeling_fontid import FontIDModel
torch.set_num_threads(2); torch.set_num_interop_threads(1)
model=FontIDModel.from_pretrained(str(UP)).eval()
processor=Siglip2ImageProcessorFast.from_pretrained(str(UP),local_files_only=True)
report=json.loads((OUT/'python-results.json').read_text(encoding='utf-8'))
maps=json.loads((UP/'class_mappings.json').read_text())
results=[]
for sample in report['samples']:
    inputs=processor(images=Image.open(sample['image']).convert('RGB'),max_num_patches=256,return_tensors='pt')
    with torch.inference_mode(): output=model(**inputs)
    logits=output['font'][0].numpy()
    top3=[maps['font'][str(i)] for i in logits.argsort()[-3:][::-1]]
    slow=np.load(OUT/(sample['id']+'.reference.npz'))
    results.append(dict(id=sample['id'],top3=top3,top1Hit=top3[0]==sample['expected'],top3Hit=sample['expected'] in top3,
                        sameTop3=top3==sample['top3'],maxInputAbs=float(np.abs(inputs['pixel_values'].numpy()-slow['pixel_values']).max())))
(OUT/'official-fast-results.json').write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps(dict(top1=sum(r['top1Hit'] for r in results),top3=sum(r['top3Hit'] for r in results),sameTop3=sum(r['sameTop3'] for r in results))))
