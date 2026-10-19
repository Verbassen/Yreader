"""Development-only FontID CPU reference, ONNX export and same-image validation."""
import json, sys, time, hashlib, copy
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFont
import torch
import onnxruntime as ort
from transformers import Siglip2ImageProcessor

ROOT = Path(__file__).resolve().parents[2]
UP = Path(__file__).resolve().parent/'upstream'
OUT = ROOT/'artifacts/qa/fontid-0.1.58'
ASSETS = ROOT/'models/fontid'
OUT.mkdir(parents=True, exist_ok=True)
sys.path.insert(0, str(UP))
from modeling_fontid import FontIDModel
torch.set_num_threads(2)
torch.set_num_interop_threads(1)
torch.backends.mha.set_fastpath_enabled(False)
maps = json.loads((UP/'class_mappings.json').read_text())
assert list(maps['font']) == [str(i) for i in range(75)]
processor = Siglip2ImageProcessor.from_pretrained(str(UP), local_files_only=True)
start = time.perf_counter()
model = FontIDModel.from_pretrained(str(UP)).eval()
load_ms = (time.perf_counter()-start)*1000
original_embeddings = model.vision.embeddings
position_weights = original_embeddings.position_embedding.weight.detach().float().numpy()
position_weights.astype('<f4').tofile(ASSETS/'positions.f32')

old = json.loads((ROOT/'artifacts/qa/font-model-0.1.57/python-results.json').read_text(encoding='utf-8'))
specs=[]
expected_alias = {'ABeeZee-Regular':'ABeeZee', 'Pacifico-Regular':'Pacifico', 'NotoSansSC[wght]':'NotoSansSC',
                  'NotoSerifSC[wght]':'NotoSerifSC', 'ZCOOLXiaoWei-Regular':'ZCOOLXiaoWei', 'Microsoft YaHei':'MicrosoftYaHei'}
for sample in old['samples']:
    specs.append(dict(id=sample['id'], image=sample['image'], text=sample['text'], expected=expected_alias.get(sample['expected'],sample['expected']), kind='same-image-as-0.1.57'))
for family,file,text in [('Arial','arial.ttf','The quick brown fox jumps over the lazy dog'),
                         ('SimHei','simhei.ttf','春天的阳光落在窗前阅读让生活更加美好'),
                         ('Kaiti','simkai.ttf','春天的阳光落在窗前阅读让生活更加美好')]:
    for length in (6,len(text)):
        string=text[:length]
        font=ImageFont.truetype('C:/Windows/Fonts/'+file,36)
        box=font.getbbox(string)
        image=Image.new('RGB',(box[2]-box[0]+12,box[3]-box[1]+12),'white')
        ImageDraw.Draw(image).text((6-box[0],6-box[1]),string,font=font,fill='black')
        path=OUT/(family+'-'+str(length)+'.png'); image.save(path)
        specs.append(dict(id=path.stem,image=str(path),text=string,expected=family,kind='additional-known-system-font'))

results=[]
example=None
for spec in specs:
    image=Image.open(spec['image']).convert('RGB')
    inputs=processor(images=image,max_num_patches=256,return_tensors='pt')
    start=time.perf_counter()
    with torch.inference_mode(): predictions=model(**inputs)
    elapsed=(time.perf_counter()-start)*1000
    logits=predictions['font'][0].numpy()
    positions=original_embeddings.resize_positional_embeddings(
        original_embeddings.position_embedding.weight.reshape(16,16,768), inputs['spatial_shapes'],256)
    tensors=dict(pixel_values=inputs['pixel_values'].numpy().astype('float32'),
                 pixel_attention_mask=inputs['pixel_attention_mask'].numpy().astype('int64'),
                 position_embeddings=positions.detach().numpy().astype('float32'))
    np.savez(OUT/(spec['id']+'.reference.npz'),**tensors)
    for key,value in tensors.items(): value.tofile(OUT/(spec['id']+'.'+key+'.bin'))
    logits.astype('<f4').tofile(OUT/(spec['id']+'.font-logits.bin'))
    top=logits.argsort()[-3:][::-1].tolist()
    result={**spec, 'inLibrary':spec['expected'] in maps['font'].values(), 'spatialShape':inputs['spatial_shapes'][0].tolist(),
            'inferenceMs':elapsed,'top3':[maps['font'][str(i)] for i in top],
            'top1Hit':maps['font'][str(top[0])]==spec['expected'],
            'top3Hit':spec['expected'] in [maps['font'][str(i)] for i in top],
            'style':maps['style'][str(predictions['style'].argmax().item())],
            'language':maps['lang'][str(predictions['lang'].argmax().item())]}
    results.append(result)
    if example is None: example=tuple(torch.from_numpy(tensors[k]) for k in tensors)

# Export the unchanged learned network with positional resizing performed outside
# the graph. C# evaluates the same resize on the saved learned 16x16 table.
# This avoids tracing a single fixed text aspect ratio into a supposedly dynamic model.
class ExternalPositions(torch.nn.Module):
    def __init__(self, patch): super().__init__(); self.patch_embedding=patch
    def forward(self,pixel_values,spatial_shapes): return self.patch_embedding(pixel_values)+spatial_shapes
model.vision.embeddings=ExternalPositions(original_embeddings.patch_embedding)
class Wrapper(torch.nn.Module):
    def __init__(self, original): super().__init__(); self.original=original
    def forward(self,pixel_values,pixel_attention_mask,position_embeddings):
        out=self.original(pixel_values,pixel_attention_mask,position_embeddings)
        return out['font'],out['lang'],out['style']
wrapper=Wrapper(model).eval()
torch.onnx.export(wrapper,example,str(ASSETS/'model.onnx'),dynamo=False,opset_version=17,
    input_names=['pixel_values','pixel_attention_mask','position_embeddings'],output_names=['font','lang','style'],
    do_constant_folding=True)

opts=ort.SessionOptions(); opts.intra_op_num_threads=2; opts.inter_op_num_threads=1
session=ort.InferenceSession(str(ASSETS/'model.onnx'),sess_options=opts,providers=['CPUExecutionProvider'])
for result in results:
    arrays=np.load(OUT/(result['id']+'.reference.npz'))
    start=time.perf_counter(); output=session.run(None,dict(arrays)); result['onnxMs']=(time.perf_counter()-start)*1000
    logits=output[0][0]
    reference=np.fromfile(OUT/(result['id']+'.font-logits.bin'),dtype='<f4')
    result['onnxMaxAbs']=float(np.max(np.abs(reference-logits)))
    result['onnxTop3']=[maps['font'][str(i)] for i in logits.argsort()[-3:][::-1]]
    assert result['onnxTop3']==result['top3'],result
    assert result['onnxMaxAbs']<.001,result

family_alias={'MicrosoftYaHei':'Microsoft YaHei','SourceHanSansSC':'Source Han Sans SC','SourceHanSerif':'Source Han Serif SC',
    'NotoSansSC':'Noto Sans SC','NotoSerifSC':'Noto Serif SC','Kaiti':'KaiTi','TimesNewRoman':'Times New Roman',
    'CourierNew':'Courier New','CascadiaCode':'Cascadia Code','CascadiaMono':'Cascadia Mono','STFangsong':'STFangsong'}
import csv
with (ROOT/'tools/FontModelValidation/upstream/google_fonts_mapping.tsv').open(encoding='utf-8') as f:
    families={r['family'] for r in csv.DictReader(f,delimiter='\t')}
normalize=lambda name: ''.join(c for c in name if c.isalnum()).lower()
labels=[]
for i in range(75):
    name=maps['font'][str(i)]
    matches=[family for family in families if normalize(family)==normalize(name)]
    family=family_alias.get(name,matches[0] if len(matches)==1 else name)
    labels.append(dict(ClassName=name,FileName='',Family=family,Variant='family',MappingSource='FontID-class_mappings; family-alias'))
(ASSETS/'labels.json').write_text(json.dumps(labels,ensure_ascii=False,indent=2),encoding='utf-8')
for filename in ['README.md','config.json','class_mappings.json','preprocessor_config.json']:
    (ASSETS/filename).write_bytes((UP/filename).read_bytes())
report=dict(revision=json.loads((UP/'hf-revision.json').read_text(encoding='utf-8-sig'))['sha'],
    torch=torch.__version__,transformers='4.55.2',referenceProcessor='Siglip2ImageProcessor (PIL bilinear, official slow implementation)',
    loadMs=load_ms,inputs=[dict(name=x.name,type=x.type,shape=x.shape) for x in session.get_inputs()],
    outputs=[dict(name=x.name,type=x.type,shape=x.shape) for x in session.get_outputs()],samples=results,
    hashes={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in ASSETS.iterdir() if p.is_file()})
(OUT/'python-results.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps(dict(loadMs=load_ms,samples=len(results),inLibrary=sum(x['inLibrary'] for x in results),
                     top1=sum(x['top1Hit'] for x in results),top3=sum(x['top3Hit'] for x in results),
                     maxOnnxError=max(x['onnxMaxAbs'] for x in results)),indent=2))
