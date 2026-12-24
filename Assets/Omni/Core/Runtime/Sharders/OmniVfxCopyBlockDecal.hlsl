// 対数用の VFX の写しのうち、デカールの出力に足す Custom HLSL ブロックの本体です。
// デカールの印を先に付けてから、共通の本体を読み込みます。箱の背面を far 面へ固定する処理は RadialVfxInject.hlsl にあります。
#define OMNI_RADIAL_VFX_DECAL_OUTPUT 1
#include "OmniVfxCopyBlock.hlsl"

void OmniRadialVfxDecal(inout VFXAttributes attributes)
{
}
