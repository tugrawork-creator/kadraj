"""
Makes what Kadraj fetches to write speech down on the computer of the user (windows/src/Speech/SpeechModel.cs).

The models were trained and published by others, see MODELS. They are taken from fixed versions, checked, and written down in
the words of ONNX opset 11: that is what the Windows ML of 2020 (Windows 10, version 2004) understands. The weights stay as
they are. With the same Python and the same packages the same file comes out every time; another zlib may pack it differently,
and then it is not the one that Kadraj expects. It says at the end which of both it is.

    pip install numpy==2.4.6 onnx==1.22.0
    python scripts/speech_model.py <folder> [<name> ...]    fetches, converts and packs all of them, or those

It puts nothing online. Kadraj fetches them from the release "speech" of this repository, which has no version of Kadraj in it:

    gh release create speech tr-1.zip en-1.zip docs/licenses/Apache-2.0.txt --prerelease --title "Speech files for Kadraj on Windows"

A pre-release, never the latest one: the links on the website and the search for updates go to that. Not a draft: nobody could
fetch it. "gh api repos/{owner}/{repo}/releases/latest" has to name the same version before and after. What is there is never
replaced, because every Kadraj knows the checksum of its files. Another model gets another name (tr-2).
"""
import hashlib, os, re, shutil, sys, tarfile, urllib.request, zipfile
import numpy as np
import onnx
from onnx import helper, numpy_helper

HF = 'https://huggingface.co/'
SHERPA = 'https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/'
OWN = {'encoder.onnx': 'encoder.int8.onnx', 'decoder.onnx': 'decoder.int8.onnx', 'joiner.onnx': 'joiner.int8.onnx', 'tokens.txt': 'tokens.txt'}
# source: the folder of the files. archive: a .tar.bz2 that has them. sha: of what comes from there; anything else is refused.
MODELS = {
    # Turkish. FastConformer (NVIDIA NeMo), trained by ufakai: Apache License 2.0
    'tr-1': dict(source=HF + 'ufakai/ufakzeka-kulak/resolve/886194bb06f71460169cd741e1fd8ed515fd9d1c/sherpa-onnx-tdt/',
                 sha={'encoder.int8.onnx': '8b19aa33674fc55ef6a37f01569be19e1b7fed5057ec1bea483c19d3ef07e4ea',
                      'decoder.int8.onnx': 'ef9ae1cc76112970f959da1351b702436ace8a3c94e7631952ba54cb4c806919',
                      'joiner.int8.onnx': '526499204410eb962dac609aed2140dbeff8d5f7e98037c187d735031ef80664',
                      'tokens.txt': 'af3092629f214e420ee9a4b563663227cd1998cdd23e1a08a41d489142499c03'},
                 notice='ufakzeka-kulak, https://huggingface.co/ufakai/ufakzeka-kulak, Apache License 2.0 (https://www.apache.org/licenses/LICENSE-2.0). Changed for Kadraj: written down in ONNX opset 11.'),
    # English. Parakeet TDT 110M by NVIDIA: CC BY 4.0. Packed for ONNX by the makers of sherpa-onnx.
    'en-1': dict(archive=SHERPA + 'sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8.tar.bz2',
                 sha={'archive': 'f628312e9fdf8686374cb01a69425c41732529d540860311f16f37cbc32cfe9b',
                      'encoder.int8.onnx': '0f35509ddeb9b39002fb077d979a9fe74f06eb0bc4dd5c34f512f82e5111d657',
                      'decoder.int8.onnx': 'f7c331c5504c2e593c76ed22b728e3f554af6c4a383dde862e719ced08b1da19',
                      'joiner.int8.onnx': 'bf7dff69e9f2cdbe9943d70da358f38b361c115ba0105bae7e908e0d6ec782f6',
                      'tokens.txt': '450e56bd2f036fe5b6aa821865838cc5aa9d8b0106134ce9a9ba0664abe6cd10'},
                 notice='Parakeet TDT-CTC 110M by NVIDIA, https://huggingface.co/nvidia/parakeet-tdt_ctc-110m, Creative Commons Attribution 4.0 (https://creativecommons.org/licenses/by/4.0/). Written down as ONNX by the sherpa-onnx project (https://github.com/k2-fsa/sherpa-onnx). Changed for Kadraj: written down in ONNX opset 11.'),
}

def older(source, target):
    m = onnx.load(source); g = m.graph
    fixed = {i.name: numpy_helper.to_array(i) for i in g.initializer}
    for n in g.node:
        if n.op_type == 'Constant':
            a = n.attribute[0]
            if a.name == 'value': fixed[n.output[0]] = numpy_helper.to_array(a.t)
    out, extra, count = [], [], 0
    def const(name, array):
        extra.append(numpy_helper.from_array(np.asarray(array), name)); fixed[name] = array; return name
    for n in g.node:
        attrs = {a.name: helper.get_attribute_value(a) for a in n.attribute}
        op = n.op_type
        if op in ('Squeeze', 'Unsqueeze', 'ReduceSum') and len(n.input) > 1:
            axes = [int(v) for v in np.atleast_1d(fixed[n.input[1]])]
            keep = {k: v for k, v in attrs.items() if k in ('keepdims',)}
            out.append(helper.make_node(op, [n.input[0]], list(n.output), n.name, axes=axes, **keep))
        elif op == 'Split':
            if len(n.input) > 1 and n.input[1]: attrs['split'] = [int(v) for v in fixed[n.input[1]]]
            out.append(helper.make_node(op, [n.input[0]], list(n.output), n.name, **{k: v for k, v in attrs.items() if k in ('axis', 'split')}))
        elif op == 'Reshape':
            assert not attrs.get('allowzero'); out.append(helper.make_node(op, list(n.input), list(n.output), n.name))
        elif op == 'Shape':
            assert not attrs, attrs; out.append(n)
        elif op == 'DequantizeLinear':
            assert np.ndim(fixed[n.input[1]]) == 0 or np.size(fixed[n.input[1]]) == 1; out.append(helper.make_node(op, list(n.input), list(n.output), n.name))
        elif op == 'LayerNormalization':
            # The way it was written before it had a name; the Windows of that time puts it together again by itself.
            assert attrs.get('axis', -1) == -1 and len(n.output) == 1; count += 1; p = f'ln{count}_'; x, scale, bias = n.input
            two, eps = const(p + 'two', np.array(2, np.float32)), const(p + 'eps', np.array(attrs['epsilon'], np.float32))
            for o, i, r, a in (('ReduceMean', [x], 'mean', dict(axes=[-1], keepdims=1)), ('Sub', [x, p + 'mean'], 'diff', {}), ('Pow', [p + 'diff', two], 'sq', {}), ('ReduceMean', [p + 'sq'], 'var', dict(axes=[-1], keepdims=1)),
                               ('Add', [p + 'var', eps], 'vare', {}), ('Sqrt', [p + 'vare'], 'std', {}), ('Div', [p + 'diff', p + 'std'], 'norm', {}), ('Mul', [p + 'norm', scale], 'scaled', {})):
                out.append(helper.make_node(o, i, [p + r], p + r, **a))
            out.append(helper.make_node('Add', [p + 'scaled', bias], list(n.output), n.name))
        elif op == 'DynamicQuantizeLSTM':
            # X, W, R, B, lengths, h, c, P, then scale and zero point of W and of R. Its weights lie the other way round.
            i = list(n.input); used_as = {}
            for w, sc, z in ((i[1], i[8], i[9]), (i[2], i[10], i[11])):
                # One scale for all of it is what the old words know; the weights themselves stay small.
                assert np.size(fixed[sc]) == 1; one = const(w + '_scale1', np.float32(np.ravel(fixed[sc])[0])); zero = const(w + '_zero1', np.ravel(fixed[z])[0])
                out.append(helper.make_node('DequantizeLinear', [w, one, zero], [w + '_f'], w + '_dq')); out.append(helper.make_node('Transpose', [w + '_f'], [w + '_t'], w + '_tr', perm=[0, 2, 1])); used_as[w] = w + '_t'
            w, r = used_as[i[1]], used_as[i[2]]
            out.append(helper.make_node('LSTM', [i[0], w, r, i[3], i[4], i[5], i[6]], list(n.output), n.name, hidden_size=attrs['hidden_size']))
        else:
            assert n.domain in ('', 'ai.onnx'), n.domain
            out.append(n)
    used = {i for n in out for i in n.input}
    keep = [i for i in list(g.initializer) + extra if i.name in used]
    names = {i.name for i in keep}
    inputs = [i for i in g.input if i.name not in names or i.name not in {x.name for x in g.initializer}]
    out = [n for n in out if n.op_type != 'Constant' or n.output[0] in used]
    graph = helper.make_graph(out, g.name, inputs, list(g.output), keep)
    r = helper.make_model(graph, opset_imports=[helper.make_opsetid('', 11)], producer_name='kadraj'); r.ir_version = 6
    for p in m.metadata_props: q = r.metadata_props.add(); q.key, q.value = p.key, p.value
    onnx.checker.check_model(r); onnx.save(r, target)

def fetch(url, target):
    if not os.path.exists(target):
        urllib.request.urlretrieve(url, target + '.part'); os.replace(target + '.part', target)
    return target

def sha(file): return hashlib.sha256(open(file, 'rb').read()).hexdigest()

def check(file, wanted):
    print(' ', os.path.basename(file), os.path.getsize(file), sha(file))
    if wanted and sha(file) != wanted: raise SystemExit(f'{file} is not what was expected')

def unpack(archive, raw):
    """Only the files that are needed, whatever folder they are in and whatever else there is."""
    with tarfile.open(archive, 'r:bz2') as t:
        for each in t:
            name = os.path.basename(each.name)
            if each.isfile() and name in OWN.values():
                with t.extractfile(each) as a, open(os.path.join(raw, name), 'wb') as b: shutil.copyfileobj(a, b)

def make(name, folder):
    m = MODELS[name]; raw, new = os.path.join(folder, name + '.source'), os.path.join(folder, name)
    os.makedirs(raw, exist_ok=True); os.makedirs(new, exist_ok=True)
    if 'archive' in m:
        f = fetch(m['archive'], os.path.join(raw, 'archive.tar.bz2')); check(f, m['sha'].get('archive')); unpack(f, raw)
    for own, theirs in OWN.items():
        f = os.path.join(raw, theirs)
        if 'source' in m: fetch(m['source'] + theirs, f)
        check(f, m['sha'].get(theirs))
        if own.endswith('.onnx'): older(f, os.path.join(new, own))
        else: shutil.copyfile(f, os.path.join(new, own))
    with open(os.path.join(new, 'NOTICE.txt'), 'w', encoding='utf-8', newline='\n') as t: t.write(m['notice'] + '\n')
    pack = os.path.join(folder, name + '.zip')
    with zipfile.ZipFile(pack, 'w') as z:
        for own in sorted([*OWN, 'NOTICE.txt']):
            i = zipfile.ZipInfo(own, (2026, 1, 1, 0, 0, 0)); i.compress_type = zipfile.ZIP_DEFLATED
            i.create_system = 0         # as on Windows, where those that Kadraj knows were packed
            with open(os.path.join(new, own), 'rb') as f: z.writestr(i, f.read(), compresslevel=9)
    print(name, 'Size =', os.path.getsize(pack), 'Hash =', sha(pack))
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'windows', 'src', 'Speech', 'SpeechModel.cs'), encoding='utf-8') as f:
        known = re.search(rf'Name = "{name}", Size = (\d+), Hash = "(\w+)"', f.read())
    print('  the one that Kadraj expects' if known and known.groups() == (str(os.path.getsize(pack)), sha(pack)) else '  NOT the one that Kadraj expects (SpeechModel.cs)')

if __name__ == '__main__':
    os.makedirs(sys.argv[1], exist_ok=True)
    for name in sys.argv[2:] or MODELS: make(name, sys.argv[1])
