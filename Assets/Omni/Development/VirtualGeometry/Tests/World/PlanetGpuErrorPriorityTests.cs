using System;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    /// <summary>高誤差を優先し、同値では入力順を保つ採用契約。GPUとの独立sort参照。</summary>
    public sealed class PlanetGpuErrorPriorityTests{
        [Test] public void TailErrorsTakeTheLimitedBudgetBeforeEarlierSmallerErrors(){
            var chosen=PlanetGpuErrorPriority.Admit(new[]{1f,2f,99f,100f},new[]{true,true,true,true},2);
            Assert.That(chosen,Is.EqualTo(new[]{false,false,true,true}));
        }
        [Test] public void IneligibleHighErrorCannotConsumeASlotAndEqualErrorsKeepInputOrder(){
            var chosen=PlanetGpuErrorPriority.Admit(new[]{100f,4f,4f,4f,2f},new[]{false,true,true,true,true},2);
            Assert.That(chosen,Is.EqualTo(new[]{false,true,true,false,false}));
        }
        [TestCase(0)] [TestCase(1)] [TestCase(5)] [TestCase(99)]
        public void CapacityAndFiniteExtremesHaveAnExactStableCount(int capacity){
            var values=new[]{0f,-0f,float.Epsilon,1f,float.MaxValue};var chosen=PlanetGpuErrorPriority.Admit(values,new[]{true,true,true,true,true},capacity);
            int count=0;foreach(bool value in chosen){if(value){count++;}}Assert.That(count,Is.EqualTo(Math.Min(capacity,5)));
            for(int i=0;i<5;i++){if(chosen[i]){for(int j=0;j<5;j++){if(!chosen[j]){Assert.That(values[i],Is.GreaterThanOrEqualTo(values[j]));}}}}
        }
        [Test] public void InvalidInputsCannotCreateAnAdmissionMask(){
            foreach(float value in new[]{-1f,float.NaN,float.PositiveInfinity,float.NegativeInfinity}){Assert.Throws<ArgumentException>(()=>PlanetGpuErrorPriority.Admit(new[]{value},new[]{true},1));}
            Assert.Throws<ArgumentException>(()=>PlanetGpuErrorPriority.Admit(new[]{1f},Array.Empty<bool>(),1));
            Assert.Throws<ArgumentException>(()=>PlanetGpuErrorPriority.Admit(new[]{1f},new[]{true},-1));
        }
    }
}
