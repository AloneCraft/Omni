using System;

namespace VirtualGeometry.World{
    public enum PlanetGpuSplitDecision:uint{Unavailable=0,KeepParent=1,Refine=2}
    public readonly struct PlanetGpuChildren{
        public readonly uint Slot0,Slot1,Slot2,Slot3,MissingMask,InvalidMask,RequestMask;
        public bool AllReady=>MissingMask==0&&InvalidMask==0;
        private PlanetGpuChildren(uint a,uint b,uint c,uint d,uint missing,uint invalid,uint requests){
            Slot0=a;Slot1=b;Slot2=c;Slot3=d;MissingMask=missing;InvalidMask=invalid;RequestMask=requests;
        }
        public static PlanetGpuChildren Inspect(PlanetGpuResidencyTable table,PlanetGpuKey parent,uint epoch,ReadOnlySpan<uint> generations){
            if(table==null){throw new ArgumentNullException(nameof(table));}
            uint a=uint.MaxValue,b=a,c=a,d=a,missing=0,invalid=0,requests=0;
            if(!parent.IsCanonical||parent.Level>=96){return new PlanetGpuChildren(a,b,c,d,15,15,0);}
            for(int child=0;child<4;child++){
                var key=parent.Child(child);uint bit=1u<<child;
                var state=table.Lookup(key,epoch,generations,out var entry,out _);
                if(state!=PlanetGpuResidency.Ready){
                    missing|=bit;
                    if(state==PlanetGpuResidency.Invalid){invalid|=bit;}
                    if(state==PlanetGpuResidency.Absent||state==PlanetGpuResidency.Stale){requests|=bit;}
                    continue;
                }
                switch(child){case 0:a=entry.Slot;break;case 1:b=entry.Slot;break;case 2:c=entry.Slot;break;default:d=entry.Slot;break;}
            }
            return new PlanetGpuChildren(a,b,c,d,missing,invalid,requests);
        }
        public PlanetGpuSplitDecision Decide(PlanetGpuResidency parentState,int level,int maximumLevel,bool budgetAllows,bool seamsAllow){
            if(parentState!=PlanetGpuResidency.Ready){return PlanetGpuSplitDecision.Unavailable;}
            if(level>=maximumLevel||!budgetAllows||!seamsAllow||!AllReady){return PlanetGpuSplitDecision.KeepParent;}
            return PlanetGpuSplitDecision.Refine;
        }
    }
}
