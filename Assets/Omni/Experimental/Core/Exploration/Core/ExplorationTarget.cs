using System;
using System.Collections.Generic;
using System.Text;

namespace Omni.Exploration{
    /// <summary>探索対象の永続ID。表示名・配列添字・SceneのInstance IDとは分離する。</summary>
    public readonly struct ExplorationTargetId:IEquatable<ExplorationTargetId>{
        private readonly string value;
        public ExplorationTargetId(string value){if(string.IsNullOrWhiteSpace(value)){throw new ArgumentException("A target ID is required",nameof(value));}this.value=value;}
        public string Value=>this.value??string.Empty;
        public bool IsEmpty=>string.IsNullOrEmpty(this.value);
        public bool Equals(ExplorationTargetId other)=>string.Equals(this.Value,other.Value,StringComparison.Ordinal);
        public override bool Equals(object obj)=>obj is ExplorationTargetId other&&this.Equals(other);
        public override int GetHashCode()=>StringComparer.Ordinal.GetHashCode(this.Value);
        public override string ToString()=>this.Value;
        public static bool operator==(ExplorationTargetId a,ExplorationTargetId b)=>a.Equals(b);
        public static bool operator!=(ExplorationTargetId a,ExplorationTargetId b)=>!a.Equals(b);
        /// <summary>プラットフォーム依存のstring.GetHashCodeを使わない生成用seed（FNV-1a 64）。</summary>
        public ulong Seed{get{ulong hash=14695981039346656037UL;foreach(byte b in Encoding.UTF8.GetBytes(this.Value)){hash=unchecked((hash^b)*1099511628211UL);}return hash;}}
    }

    public enum ExplorationProfile{Representative,Standard,Full}
    public enum ExplorationTargetKind{Star,RockyPlanet,GiantPlanet,Satellite,DwarfPlanet,SmallBody,StellarSystem,Galaxy,Nebula}
    public enum SurfaceEvidence{MeasuredHeight,MeasuredShape,ImageEstimated,Procedural,None}
    public enum ExplorationAction{Frame,Approach,Land}

    /// <summary>UI/検索が参照する不変なカタログ項目。物理値の正本はSourceに示す既存カタログ/観測資料。</summary>
    public sealed class ExplorationTarget{
        public ExplorationTargetId Id{get;}
        public ExplorationTargetId Parent{get;}
        public string Name{get;}
        public string SearchName{get;}
        public ExplorationTargetKind Kind{get;}
        public SurfaceEvidence SurfaceEvidence{get;}
        public double RadiusMeters{get;}
        public bool EstimatedRadius{get;}
        public string Source{get;}
        public int LegacyBody{get;}
        public int MinorRow{get;}
        public bool Representative{get;}
        public ulong Seed=>this.Id.Seed;
        public bool CanLand=>this.Kind!=ExplorationTargetKind.Star&&this.Kind!=ExplorationTargetKind.GiantPlanet&&this.Kind!=ExplorationTargetKind.Galaxy&&this.Kind!=ExplorationTargetKind.Nebula&&this.Kind!=ExplorationTargetKind.StellarSystem;
        public ExplorationTarget(ExplorationTargetId id,ExplorationTargetId parent,string name,string aliases,ExplorationTargetKind kind,double radiusMeters,bool estimatedRadius,SurfaceEvidence evidence,string source,int legacyBody=-1,int minorRow=-1,bool representative=false){
            if(id.IsEmpty||string.IsNullOrWhiteSpace(name)||!(radiusMeters>0)||double.IsInfinity(radiusMeters)){throw new ArgumentException("Invalid exploration descriptor");}
            this.Id=id;this.Parent=parent;this.Name=name;this.SearchName=name+" "+(aliases??string.Empty);this.Kind=kind;this.RadiusMeters=radiusMeters;this.EstimatedRadius=estimatedRadius;this.SurfaceEvidence=evidence;this.Source=source??string.Empty;this.LegacyBody=legacyBody;this.MinorRow=minorRow;this.Representative=representative;
        }
    }

    /// <summary>特定Sceneや天体enumに依存しない検索入口。profileは初期表示だけに使う。</summary>
    public interface IExplorationCatalog{
        IEnumerable<ExplorationTarget> All{get;}
        ExplorationTarget Get(ExplorationTargetId id);
        IEnumerable<ExplorationTarget> Search(string query,int limit);
    }
}
