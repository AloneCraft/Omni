using System;
using System.Collections.Generic;

namespace Omni.Verification
{
    // The browser and the offline reader replay the same requested distances.
    // Only the four rendered views decide whether a sample resolves the plates.
    public sealed class WebReachSearch
    {
        public static readonly double[] Gaps = { 1e-6,1e-5,1e-4,.001,.01,.05,.1,1,10,100 };
        readonly SortedDictionary<double,double> samples = new SortedDictionary<double,double>();
        readonly bool standard;
        readonly double stepDistance, cap, clear, gap;
        double start, end;
        int local, iterations;
        public double Request { get; private set; }
        public double Distance => standard ? (double)(float)Request : Request;
        public double Pass { get; private set; } = double.NaN;
        public double Fail { get; private set; } = double.NaN;
        public string State { get; private set; } = "Searching";
        public bool Finished => State!="Searching" && State!="LocalScan";

        public WebReachSearch(string mode, double gap, double near, double far, double logStep, double offsetWidths)
        {
            if (Array.IndexOf(DepthPhaseGrid.Modes,mode)<0 || Array.IndexOf(Gaps,gap)<0 ||
                !(near>0 && far>near && double.IsFinite(far) && offsetWidths>0 && double.IsFinite(offsetWidths)))
                throw new ArgumentException("Invalid reach configuration");
            this.gap=gap;
            standard=mode.StartsWith("standard",StringComparison.Ordinal);
            if (standard ? logStep!=0 : !(logStep>0 && double.IsFinite(logStep)))
                throw new ArgumentException("Invalid reach encoding");
            cap=standard ? far*.95-gap : Math.Min(1e27,far*.95-gap);
            clear=mode=="standard16" ? near/(.5/65535*(1-near/far)+near/far) : double.PositiveInfinity;
            Request=Math.Max(near*1.25,gap*(standard ? Math.Max(2,(offsetWidths-.5)/.75) : 32));
            double k=mode=="standard16" ? 65535 : 16777215;
            stepDistance=!standard ? gap/(Math.Pow(2,logStep)-1) : mode=="standard" ? double.NaN :
                (Math.Sqrt(gap*gap+4*near/(1-near/far)*gap*k)-gap)/2;
            if (Request>=cap) throw new ArgumentException("Unusable clip range");
        }

        public void Observe(double actual, int pixels, int a, int b, int reversed)
        {
            if (Finished || pixels<0 || pixels>1280*720 || a<0 || b<0 || a>pixels || b>pixels ||
                reversed<Math.Max(0,a+b-pixels) || reversed>Math.Min(a,b) ||
                !(standard ? actual==(double)(float)(Distance+gap)-Distance : Math.Abs(actual-gap)<=1e-10))
                throw new FormatException("Invalid reach observation");
            if (pixels<100) { State="InsufficientCoverage"; return; }
            if (actual<=0) { State="FloatInputLimit"; return; }
            // This is a theoretical exclusion. The color readback cannot prove a clear depth code.
            if (Distance+actual>=clear) { State="TheoreticalClearLimit"; return; }
            samples[Distance]=DepthErrorMetric.Average(pixels,a,b);
            Pass=Fail=double.NaN;
            bool later=false;
            foreach (var p in samples)
            {
                if (double.IsNaN(Fail))
                {
                    if (p.Value>DepthErrorMetric.Primary) Fail=p.Key;
                    else Pass=p.Key;
                }
                else if (p.Value<=DepthErrorMetric.Primary) later=true;
            }
            if (++iterations>=112) { State="IterationLimit"; return; }
            if (double.IsNaN(Fail))
            {
                if (Distance>=cap || Request>=cap) { State=standard ? "FarClipMargin" : "RangeLimit"; return; }
                double d=Distance;
                Request=Math.Min(cap,d*(d>=stepDistance*.5 && d<stepDistance*2 ? 1.125 : 2));
                if (d<50000 && Request>50000) Request=50000;
                return;
            }
            if (double.IsNaN(Pass)) { State="NoMeasuredPass"; return; }
            if (local==0) { start=Pass; end=Math.Min(cap,Fail*1.25); }
            if (local<16)
            {
                State="LocalScan";
                Request=start*Math.Pow(end/start,++local/16d);
            }
            else if (Fail-Pass>Fail/256)
            {
                State="Searching";
                Request=Math.Sqrt(Pass*Fail);
            }
            else State=later ? "NonMonotonic" : "LocalBracket";
        }
    }
}
