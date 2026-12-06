"""Exercise opt-in profile verification without signing or changing real IPAs."""
import hashlib
import json
from pathlib import Path
import plistlib
import subprocess
import sys
import tempfile
import zipfile

repo = Path(__file__).resolve().parents[2]
sha = lambda data: hashlib.sha256(data).hexdigest()
with tempfile.TemporaryDirectory() as directory:
    root = Path(directory)
    verifier = root / 'verify.py'
    verifier.write_bytes((repo / 'scripts/verify-legacy-baseline.py').read_bytes())
    profile = {'helper_sha256': sha(b'optimized')}
    (root / 'low-memory-helper.json').write_text(json.dumps(profile))
    manifest = {
        'baseline': {'version': 'test', 'build': 43}, 'max_ipa_bytes': 300000000,
        'fna_sha256': sha(b'fna'), 'hooks_sha256': sha(b'hooks'),
        'detours_sha256': sha(b'detours'), 'allowed_game_sha256': [sha(b'game')],
        'helper_sha256': sha(b'baseline'),
        'graphics_index_sha256': sha(b'[]'), 'audio_index_sha256': sha(b'[]'),
    }
    (root / 'legacy-baseline.json').write_text(json.dumps(manifest))
    prefix = 'Payload/Test.app/'
    files = {
        prefix + 'Assets/legacy-baseline.json': json.dumps(manifest).encode(),
        prefix + 'Info.plist': plistlib.dumps({'CFBundleVersion': '49',
            'UISupportedInterfaceOrientations': ['UIInterfaceOrientationPortrait',
                'UIInterfaceOrientationLandscapeLeft', 'UIInterfaceOrientationLandscapeRight']}),
    }
    game = prefix + 'BundledGames/tModLoader-1.3/'
    for name, data in [('FNA.dll', b'fna'), ('TerrariaHooks.dll', b'hooks'),
                       ('MonoMod.RuntimeDetour.dll', b'detours'),
                       ('tModLoader.Legacy.exe', b'game'), ('LegacyTextureStreaming.dll', b'baseline')]:
        files[game + name] = data

    def verify(entries, memory, succeeds):
        ipa = root / 'test.ipa'
        with zipfile.ZipFile(ipa, 'w') as archive:
            for name, data in entries.items():
                archive.writestr(name, data)
        result = subprocess.run([sys.executable, str(verifier), str(ipa),
                                 *(['--memory-helper'] if memory else [])], capture_output=True)
        assert (result.returncode == 0) == succeeds, result.stdout + result.stderr

    verify(files, False, True)
    candidate = dict(files)
    candidate[game + 'LegacyTextureStreaming.dll'] = b'optimized'
    marker = prefix + 'Assets/low-memory-helper.json'
    candidate[marker] = json.dumps(profile).encode()
    verify(candidate, True, True)
    verify(candidate, False, False)
    for name in [game + 'LegacyTextureStreaming.dll', game + 'FNA.dll',
                 game + 'TerrariaHooks.dll', game + 'MonoMod.RuntimeDetour.dll',
                 game + 'tModLoader.Legacy.exe', marker]:
        verify({**candidate, name: b'{}'}, True, False)
    verify({**candidate, game + 'Content/Images/changed.xnb': b'changed'}, True, False)
print('PASS: baseline/opt-in selection; reject altered helper, marker, engine, FNA, hooks, detours and assets.')
