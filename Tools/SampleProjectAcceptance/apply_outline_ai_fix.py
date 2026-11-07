"""Apply the three allowed Shader edits for the recorded outline AI request.

This deliberately targets one reproduced sample, not arbitrary custom shaders.
It never edits a Material, scene, package, generated shader or confirmation flag.
"""
import argparse
import json
from pathlib import Path

SOURCE = 'Assets/ThirdParty/PerObjectOutlineRenderGraph/BlurredBufferMultiObjectOutline/OutlineColorAndStencil.shader'
GUID = 'c4f17eb9239a68045a995537d1de7423'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path)
    args = parser.parse_args()
    project = args.project.resolve()
    if not project.is_relative_to(Path(r'D:\CodexTemp\OmniSampleAcceptance')):
        raise RuntimeError('Only an owned disposable sample fork can be edited')
    directory = project / 'UserSettings/Omni/AiConversion' / GUID
    request = json.loads((directory / 'request.json').read_text(encoding='utf-8-sig'))
    if request['source'] != SOURCE or SOURCE not in request['watchedPaths']:
        raise RuntimeError('The committed request does not authorize this source')
    source = project / SOURCE
    text = source.read_bytes().decode('utf-8-sig')
    newline = '\r\n' if '\r\n' in text else '\n'
    replacements = [
        ('Shader "Hidden/Outline Color And Stencil"', 'Shader "Omni Sample/Outline Color And Stencil"'),
        ('"RenderPipeline" = "UniversalRenderPipeline"', '"RenderPipeline" = "UniversalPipeline"'),
        ('#pragma vertex vert', '#pragma target 4.5' + newline + '            #pragma vertex vert'),
    ]
    for before, after in replacements:
        if text.count(before) != 1:
            raise RuntimeError('Unexpected source: ' + before)
        text = text.replace(before, after, 1)
    source.write_bytes(text.encode('utf-8'))
    reasons = {
        1: 'Hidden/を外し、専用のOmni Sample名へ変更。',
        2: '元のHLSLPROGRAMを維持し、CGPROGRAMやSurface Shaderはない。',
        3: 'URPの正規タグUniversalPipelineへ修正。',
        4: '元のCore.hlslの論理includeを維持。',
        5: '頂点は元のTransformObjectToHClipのまま。禁止される行列積や関数はない。',
        6: '変換用のUnity関数をdefine/undefしていない。',
        7: '唯一のPropertyである_BaseColorはUnityPerMaterial内にある。',
        8: 'target 4.5を追加。入力structはPass内で、vertexは1引数の形。',
        9: '自作includeはなく、既存のPackages論理パスを維持。',
        10: '定色Unlitで照明関数を呼ばない。',
        11: 'Pass順、LightMode未指定、Stencil、ZTest等の描画状態を変更していない。',
        12: 'UsePass、Dependency、固定機能命令はない。',
        13: 'GetVertexPositionInputsや物理positionWSの利用はない。',
        14: 'keywordは追加していない。利用元は独自のDrawRendererで、URP Render Objectsではない。',
    }
    result = {
        'schema': 'omni.ai-conversion-result/1', 'source': SOURCE, 'attempt': request['attempt'],
        'route': 'A', 'routeReason': 'URPの単一の定色mesh/stencil Pass。名前とタグを正規化し、推奨のSM4.5を明示する。',
        'action': 'modified', 'modifiedFiles': [SOURCE],
        'rules': [{'id': i, 'result': 'PASS' if i not in [10, 13] else 'N/A', 'reason': reasons[i]} for i in range(1, 15)],
        'humanDecisions': [{'kind': 'visual', 'location': 'Multi-Object Outliner Renderer Feature',
                            'detail': '生成後の機械判定と、Project-wide適用後のStandard/Logarithmic描画比較が必要。'}],
        'unverified': ['生成Shaderの全Passコンパイルは取り込み後に製品の判定へ渡す。',
                       '実描画、遠距離、BRG、Playerの同等性はこのソース修正だけでは判定しない。'],
        'graph': {'mode': '', 'customFunctionFiles': [], 'steps': []}, 'experimental': False,
    }
    (directory / 'result.json').write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps({'source': str(source), 'attempt': request['attempt'], 'result': str(directory / 'result.json')}))


if __name__ == '__main__':
    main()
