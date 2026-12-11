import hashlib, json, pathlib

cloud = pathlib.Path(r'C:\YZD\app\takeover\cloud')
abl_dir = pathlib.Path(r'C:\YZD\forwarder\data\abl')
owner, repo = 'yuanzidan5189', 'yzd-toolbox'
rel_base = 'https://github.com/%s/%s/releases/download/models-v1/' % (owner, repo)
mirrors = [
    'https://gh-proxy.org/' + rel_base,
    'https://ghproxy.net/' + rel_base,
]

def md5(p):
    h = hashlib.md5()
    with open(p, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''):
            h.update(chunk)
    return h.hexdigest()

models = {}
for d in sorted(cloud.iterdir()):
    if not d.is_dir():
        continue
    code = d.name
    pkg = d / 'DowngradePackage.7z'
    if not pkg.exists():
        continue

    pkg_asset = code + '_DowngradePackage.7z'
    abl_asset = code + '_abl.elf'

    entry = {
        'pkgSize': pkg.stat().st_size,
        'pkgMd5': md5(pkg),
        'pkgUrls': [rel_base + pkg_asset, mirrors[0] + pkg_asset, mirrors[1] + pkg_asset],
    }

    cands = sorted(abl_dir.glob(code + '*.elf')) or sorted(abl_dir.glob(code + '*'))
    if cands:
        abl = cands[0]
        entry['ablSize'] = abl.stat().st_size
        entry['ablMd5'] = md5(abl)
        entry['ablUrls'] = [rel_base + abl_asset, mirrors[0] + abl_asset, mirrors[1] + abl_asset]

    models[code] = entry

out = pathlib.Path(r'C:\YZD\dist\models.json')
out.write_text(json.dumps(models, ensure_ascii=False, indent=2), encoding='utf-8')
print('models:', len(models), 'bytes:', out.stat().st_size)
first = list(models)[0]
print('sample', first, models[first]['pkgUrls'][0])
print('missing abl:', [k for k, v in models.items() if 'ablUrls' not in v])
