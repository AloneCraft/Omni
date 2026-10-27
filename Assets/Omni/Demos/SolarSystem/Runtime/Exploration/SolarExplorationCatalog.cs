using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Exploration{
    /// <summary>既存32天体とSMB1全件を統合するadapter。元のenum・binary・物理カタログを上書きしない。</summary>
    public sealed class SolarExplorationCatalog:IExplorationCatalog{
        private readonly List<ExplorationTarget> all=new List<ExplorationTarget>();
        private readonly Dictionary<ExplorationTargetId,ExplorationTarget> byId=new Dictionary<ExplorationTargetId,ExplorationTarget>();
        private readonly ExplorationTargetId[] minorIds;
        private readonly Dictionary<ExplorationTargetId,List<int>> sourceRows=new Dictionary<ExplorationTargetId,List<int>>();
        private readonly SolarMinorBodyTable minor;
        private static readonly string[] Japanese={"太陽","水星","金星","地球","月","火星","木星","土星","天王星","海王星","フォボス","ダイモス","イオ","エウロパ","ガニメデ","カリスト","ミマス","エンケラドス","テティス","ディオネ","レア","タイタン","イアペトス","ミランダ","アリエル","ウンブリエル","チタニア","オベロン","トリトン","冥王星","カロン","ケレス"};
        private SolarExplorationCatalog(SolarMinorBodyTable minor){this.minor=minor;this.minorIds=new ExplorationTargetId[minor.Count];}
        public int Count=>this.all.Count;
        public IEnumerable<ExplorationTarget> All=>this.all;
        public static ExplorationTargetId IdOf(SolarBody body)=>new ExplorationTargetId("naif:"+SolarBodies.NaifId(body).ToString(CultureInfo.InvariantCulture));
        public ExplorationTarget Get(ExplorationTargetId id)=>this.byId.TryGetValue(id,out ExplorationTarget target)?target:throw new KeyNotFoundException(id.Value);
        public ExplorationTargetId MinorId(int row)=>this.minorIds[row];
        public SolarMinorBodyTable MinorTable=>this.minor;
        /// <summary>同一対象の元行。重複した観測/要素を捨てず、凍結catalogueの先頭行を互換表示に用いる。</summary>
        public IReadOnlyList<int> MinorRowsFor(ExplorationTargetId id)=>this.sourceRows.TryGetValue(id,out List<int> rows)?rows:Array.Empty<int>();

        public static SolarExplorationCatalog Create(byte[] bytes){
            var c=new SolarExplorationCatalog(SolarMinorBodyTable.Read(bytes));
            foreach(SolarBody body in SolarBodies.All){
                bool satellite=SolarBodies.IsSatellite(body),giant=body>=SolarBody.Jupiter&&body<=SolarBody.Neptune;
                ExplorationTargetKind kind=body==SolarBody.Sun?ExplorationTargetKind.Star:giant?ExplorationTargetKind.GiantPlanet:satellite?ExplorationTargetKind.Satellite:SolarBodies.IsDwarf(body)?ExplorationTargetKind.DwarfPlanet:ExplorationTargetKind.RockyPlanet;
                SurfaceEvidence evidence=body==SolarBody.Moon||body==SolarBody.Mercury||body==SolarBody.Mars||body==SolarBody.Earth?SurfaceEvidence.MeasuredHeight:SolarBodies.HasRealShape(body)?SurfaceEvidence.MeasuredShape:body==SolarBody.Sun||giant?SurfaceEvidence.None:body==SolarBody.Venus||body==SolarBody.Io||body==SolarBody.Titan||body==SolarBody.Miranda||body==SolarBody.Umbriel||body==SolarBody.Oberon?SurfaceEvidence.Procedural:SurfaceEvidence.ImageEstimated;
                c.Add(new ExplorationTarget(IdOf(body),satellite?IdOf(SolarBodies.Parent(body)):body==SolarBody.Sun?default:IdOf(SolarBody.Sun),body.ToString(),Japanese[(int)body],kind,SolarSystemEphemeris.RadiiMeters(body).X,false,evidence,"IAU pck00011 / existing Celestial catalogue",(int)body,-1,(int)body<10));
            }
            var visiting=new bool[c.minor.Count];
            for(int i=0;i<c.minor.Count;i++){c.ResolveMinorId(i,visiting);}
            for(int i=0;i<c.minor.Count;i++){
                var row=c.minor[i];var id=c.minorIds[i];
                if(!c.sourceRows.TryGetValue(id,out List<int> rows)){rows=new List<int>();c.sourceRows.Add(id,rows);}rows.Add(i);
                if(c.byId.ContainsKey(id)){continue;}
                var kind=row.IsMoon?ExplorationTargetKind.Satellite:row.Kind==SolarMinorBodyKind.DwarfPlanet?ExplorationTargetKind.DwarfPlanet:ExplorationTargetKind.SmallBody;
                c.Add(new ExplorationTarget(id,c.ParentId(row.Parent),row.Name,string.Empty,kind,row.Radius,row.HasEstimatedRadius,SurfaceEvidence.Procedural,"existing SMB1 / JPL SSD, SBDB",-1,i));
            }
            return c;
        }

        private void Add(ExplorationTarget target){this.byId.Add(target.Id,target);this.all.Add(target);}
        private ExplorationTargetId ResolveMinorId(int i,bool[] visiting){
            if(i<0||i>=this.minor.Count){throw new ArgumentException("Invalid minor parent row");}
            if(!this.minorIds[i].IsEmpty){return this.minorIds[i];}
            if(visiting[i]){throw new ArgumentException("Minor catalogue contains a parent cycle");}
            visiting[i]=true;var row=this.minor[i];ExplorationTargetId id;
            if(row.Kind==SolarMinorBodyKind.DwarfPlanet&&(row.Name=="Pluto"||row.Name=="Ceres")){id=IdOf(row.Name=="Pluto"?SolarBody.Pluto:SolarBody.Ceres);}
            else if(row.IsMoon&&row.Name=="Charon"){id=IdOf(SolarBody.Charon);}
            else{
                string parent=row.Parent>=SolarMinorBodyTable.MinorParentBase?this.ResolveMinorId(row.Parent-SolarMinorBodyTable.MinorParentBase,visiting).Value:this.ParentId(row.Parent).Value;
                // SMB1は元のSBDB IDを持たない。凍結した元名称と親/衛星区分をIDにし、表示翻訳は含めない。
                string canonical=row.Name.Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant();
                id=new ExplorationTargetId("smb1:"+(row.IsMoon?"satellite:"+parent+":":"body:")+canonical);
            }
            visiting[i]=false;this.minorIds[i]=id;return id;
        }
        private ExplorationTargetId ParentId(int parent){
            if(parent<0){return IdOf(SolarBody.Sun);}
            if(parent<SolarMinorBodyTable.MinorParentBase){if(parent>=SolarBodies.Count){throw new ArgumentException("Invalid primary parent");}return IdOf((SolarBody)parent);}
            int row=parent-SolarMinorBodyTable.MinorParentBase;
            if(row<0||row>=this.minorIds.Length||this.minorIds[row].IsEmpty){throw new ArgumentException("Minor parent is unresolved");}
            return this.minorIds[row];
        }
        public IEnumerable<ExplorationTarget> InitialTargets(ExplorationProfile profile){foreach(var target in this.all){if(profile==ExplorationProfile.Full||profile==ExplorationProfile.Standard&&target.LegacyBody>=0||profile==ExplorationProfile.Representative&&target.Representative){yield return target;}}}
        public IEnumerable<ExplorationTarget> Search(string query,int limit){
            if(limit<1||limit>1000){throw new ArgumentOutOfRangeException(nameof(limit));}
            query=(query??string.Empty).Trim();int count=0;
            foreach(var target in this.all){if(query.Length==0||target.SearchName.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0){yield return target;if(++count==limit){yield break;}}}
        }
    }
}
