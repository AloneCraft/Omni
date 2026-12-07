using System.Diagnostics;

namespace Omni.Asteria{
    /// <summary>
    /// 空のブラックホールの表（逆数半径 u(b, φ)、全偏向角 α(b)、黒体の色）を、時間予算の範囲で少しずつ作ります。
    /// 起動で一度に作ると約 20 ms かかるので（Web はスレッドが無く、ビルドの待機にも響く）、1 フレームの予算（既定 3 ms）で分けて進めます。
    /// 列（b）・点ごとに独立なので、分け方によらず結果は同じです（決定論）。保存しない実行時の生成物で、アセットの容量に入りません。
    /// </summary>
    public sealed class AsteriaBlackHoleTables{
        /// <summary>逆数半径の表。PhiCount × ImpactCount（行 = φ、列 = b。テクスチャの並びと同じ）。</summary>
        public readonly float[] InverseRadius=new float[AsteriaBlackHoleLens.PhiCount*AsteriaBlackHoleLens.ImpactCount];
        /// <summary>全偏向角の表（DeflectionCount 点）。</summary>
        public readonly float[] Deflection=new float[AsteriaBlackHoleLens.DeflectionCount];
        /// <summary>黒体の色の表（AsteriaBlackHoleColor.Count 点 × RGB）。演出の色（PhysicalColor = false）が引く。</summary>
        public readonly float[] Chroma=new float[AsteriaBlackHoleColor.Count*3];
        /// <summary>物理の色（PhysicalColor = true）の黒体の色の表（AsteriaBlackHoleColor.PhysicalCount 点 × RGB）。値は <see cref="AsteriaBlackHoleColor.PhysicalRoot"/> 乗根（HLSL が補間後に 8 乗する）。</summary>
        public readonly float[] ChromaPhysical=new float[AsteriaBlackHoleColor.PhysicalCount*3];

        private int impactDone,deflectionDone,chromaDone,physicalDone;

        /// <summary>全部作り終えたか。</summary>
        public bool IsComplete=>this.impactDone>=AsteriaBlackHoleLens.ImpactCount&&this.deflectionDone>=AsteriaBlackHoleLens.DeflectionCount&&this.chromaDone>=AsteriaBlackHoleColor.Count&&this.physicalDone>=AsteriaBlackHoleColor.PhysicalCount;

        /// <summary>進み具合（0..1）。</summary>
        public double Progress{
            get{
                double total=AsteriaBlackHoleLens.ImpactCount+AsteriaBlackHoleLens.DeflectionCount+AsteriaBlackHoleColor.Count+AsteriaBlackHoleColor.PhysicalCount;
                return (this.impactDone+this.deflectionDone+this.chromaDone+this.physicalDone)/total;
            }
        }

        /// <summary>全部を一度に作ります（試験用）。</summary>
        public static AsteriaBlackHoleTables BuildAll(){
            var tables=new AsteriaBlackHoleTables();
            tables.Advance(double.PositiveInfinity);
            return tables;
        }

        /// <summary>時間予算（ミリ秒）の範囲で作ります。予算が尽きていても、完成していなければ 1 単位（1 列・1 点）は進めます。</summary>
        public void Advance(double milliseconds){
            var watch=Stopwatch.StartNew();
            while(!this.IsComplete){
                if(this.impactDone<AsteriaBlackHoleLens.ImpactCount){
                    AsteriaBlackHoleLens.FillInverseRadiusColumn(this.InverseRadius,this.impactDone);
                    this.impactDone++;
                }else if(this.deflectionDone<AsteriaBlackHoleLens.DeflectionCount){
                    this.Deflection[this.deflectionDone]=AsteriaBlackHoleLens.DeflectionAt(this.deflectionDone);
                    this.deflectionDone++;
                }else if(this.chromaDone<AsteriaBlackHoleColor.Count){
                    AsteriaBlackHoleColor.FillEntry(this.Chroma,this.chromaDone*3,this.chromaDone);
                    this.chromaDone++;
                }else{
                    AsteriaBlackHoleColor.FillPhysicalEntry(this.ChromaPhysical,this.physicalDone*3,this.physicalDone);
                    this.physicalDone++;
                }
                if(watch.Elapsed.TotalMilliseconds>=milliseconds){break;}
            }
        }
    }
}
