"""Build an offline allowlist from pinned Google Fonts tree and verified family spellings."""
import csv,json
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
UP=Path(__file__).resolve().parent/'upstream'
revision=(ROOT/'tools/FontModelValidation/fonts/revision.txt').read_text().strip()
tree=json.loads((UP/'google-fonts-tree.json').read_text(encoding='utf-8-sig'))
assert not tree.get('truncated')
paths={item['path'] for item in tree['tree'] if item['type']=='blob'}
with (ROOT/'tools/FontModelValidation/upstream/google_fonts_mapping.tsv').open(encoding='utf-8') as f:
    families={r['family'] for r in csv.DictReader(f,delimiter='\t') if r['family']!='NONE'}
normalize=lambda name: ''.join(c for c in name if c.isalnum()).lower()
catalog=[]
for family in sorted(families):
    folder='ofl/'+normalize(family)
    license_path=folder+'/OFL.txt'
    if license_path not in paths: continue
    options=[p for p in paths if p.startswith(folder+'/') and p.endswith('.ttf') and
             ('-Regular.ttf' in p or '[' in p) and 'Italic' not in p and '-Bold' not in p]
    if not options: continue
    font_path=sorted(options,key=lambda p: ('-Regular.ttf' not in p,len(p),p))[0]
    filename=font_path.rsplit('/',1)[1]
    catalog.append(dict(Id='google-'+normalize(family),Name=family,Family=family,Repository='google/fonts',FileName=filename,
        FontUrl=f'https://raw.githubusercontent.com/google/fonts/{revision}/{font_path}',
        LicenseUrl=f'https://raw.githubusercontent.com/google/fonts/{revision}/{license_path}'))
target=ROOT/'src/Yreader.App/Assets/font-downloads.json'
target.write_text(json.dumps(catalog,ensure_ascii=False,indent=2),encoding='utf-8')
print(f'{len(catalog)} OFL families, revision={revision}')
for name in ['Noto Sans SC','Noto Serif SC','Geostar','Diplomata SC','Zen Tokyo Zoo','Roboto','Ma Shan Zheng']:
    print(name,[f['FileName'] for f in catalog if f['Family']==name])
