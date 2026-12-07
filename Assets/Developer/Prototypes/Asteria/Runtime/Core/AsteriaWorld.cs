using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 寸法表（Data/AsteriaWorld.json）の 1 つの節。数値は「数値そのもの」か「{value, provenance} の組」のどちらでも読めます。
    /// 生成器・Scene の組み立て・テストは、寸法をすべてこの節から読みます（コードに寸法を直書きしない）。
    /// </summary>
    public sealed class AsteriaNode{
        private readonly Dictionary<string,object> values;

        /// <summary>寸法表の中での位置（エラーの表示に使います。例: landmarks.centralSpire）。</summary>
        public string Path{get;}

        internal AsteriaNode(Dictionary<string,object> values,string path){
            this.values=values??throw new ArgumentNullException(nameof(values));
            this.Path=path;
        }

        /// <summary>キーがあるかどうか。</summary>
        public bool Has(string key)=>this.values.ContainsKey(key);

        /// <summary>数値を読みます。{value, provenance} の組なら value を返します。無い・数値でないときは例外です。</summary>
        public double Number(string key){
            if(this.TryNumber(key,out double value)){return value;}
            throw new KeyNotFoundException($"寸法表に数値 {this.Path}.{key} がありません。");
        }

        /// <summary>数値を読みます。無ければ false。</summary>
        public bool TryNumber(string key,out double value){
            value=0;
            if(!this.values.TryGetValue(key,out object raw)){return false;}
            if(raw is double d){value=d;return true;}
            if(raw is Dictionary<string,object> pair&&pair.TryGetValue("value",out object inner)&&inner is double v){value=v;return true;}
            return false;
        }

        /// <summary>整数を読みます（seed や階層の番号）。小数部があれば例外です。</summary>
        public int Integer(string key){
            double value=this.Number(key);
            if(Math.Abs(value-Math.Round(value))>1e-9||value>int.MaxValue||value<int.MinValue){
                throw new FormatException($"寸法表の {this.Path}.{key} は整数ではありません: {value}");
            }
            return (int)Math.Round(value);
        }

        /// <summary>文字列を読みます。</summary>
        public string Text(string key){
            if(this.values.TryGetValue(key,out object raw)&&raw is string s){return s;}
            throw new KeyNotFoundException($"寸法表に文字列 {this.Path}.{key} がありません。");
        }

        /// <summary>子の節を読みます。</summary>
        public AsteriaNode Child(string key){
            if(this.values.TryGetValue(key,out object raw)&&raw is Dictionary<string,object> child){return new AsteriaNode(child,$"{this.Path}.{key}");}
            throw new KeyNotFoundException($"寸法表に節 {this.Path}.{key} がありません。");
        }

        /// <summary>節の配列を読みます。</summary>
        public IReadOnlyList<AsteriaNode> Children(string key){
            if(!this.values.TryGetValue(key,out object raw)||raw is not List<object> list){
                throw new KeyNotFoundException($"寸法表に配列 {this.Path}.{key} がありません。");
            }
            var result=new List<AsteriaNode>(list.Count);
            for(int i=0;i<list.Count;i++){
                if(list[i] is not Dictionary<string,object> item){throw new FormatException($"寸法表の {this.Path}.{key}[{i}] は節ではありません。");}
                result.Add(new AsteriaNode(item,$"{this.Path}.{key}[{i}]"));
            }
            return result;
        }

        /// <summary>数値の配列を読みます。</summary>
        public double[] Numbers(string key){
            if(!this.values.TryGetValue(key,out object raw)||raw is not List<object> list){
                throw new KeyNotFoundException($"寸法表に数値の配列 {this.Path}.{key} がありません。");
            }
            var result=new double[list.Count];
            for(int i=0;i<list.Count;i++){
                if(list[i] is not double d){throw new FormatException($"寸法表の {this.Path}.{key}[{i}] は数値ではありません。");}
                result[i]=d;
            }
            return result;
        }
    }

    /// <summary>
    /// 寸法表の全体。Asteria.unity の AsteriaWorldSource が持つ TextAsset から読み、生成器とテストへ渡します。
    /// </summary>
    public sealed class AsteriaWorld{
        /// <summary>寸法表の資産のパス（Editor の組み立てとテストが読みます）。</summary>
        public const string AssetPath="Assets/Developer/Prototypes/Asteria/Data/AsteriaWorld.json";

        /// <summary>根の節。</summary>
        public AsteriaNode Root{get;}

        private AsteriaWorld(AsteriaNode root){this.Root=root;}

        /// <summary>JSON の文字列から読みます。</summary>
        public static AsteriaWorld Parse(string json){
            if(AsteriaJson.Parse(json) is not Dictionary<string,object> root){throw new FormatException("寸法表の根はオブジェクトでなければなりません。");}
            var world=new AsteriaWorld(new AsteriaNode(root,"world"));
            if(world.Root.Text("schema")!="omni.asteria.world/1"){throw new FormatException("寸法表の schema が omni.asteria.world/1 ではありません。");}
            return world;
        }

        /// <summary>TextAsset から読みます。</summary>
        public static AsteriaWorld FromAsset(TextAsset asset){
            if(asset==null){throw new ArgumentNullException(nameof(asset));}
            return Parse(asset.text);
        }

        /// <summary>乱数の種。</summary>
        public uint Seed=>(uint)this.Root.Integer("seed");

        /// <summary>重力定数（m^3 kg^-1 s^-2）。</summary>
        public double G=>this.Root.Child("constants").Number("gravitationalConstant");

        /// <summary>惑星の半径（m）。</summary>
        public double PlanetRadius=>this.Root.Child("planet").Number("radius");

        /// <summary>惑星の質量（kg）。</summary>
        public double PlanetMass=>this.Root.Child("planet").Number("massEarth")*this.Root.Child("constants").Number("earthMass");

        /// <summary>惑星の重力定数 GM（m^3/s^2）。</summary>
        public double PlanetGm=>this.G*this.PlanetMass;

        /// <summary>寸法表の節を名前でたどります（例: Node("landmarks","centralSpire")）。</summary>
        public AsteriaNode Node(params string[] path){
            AsteriaNode node=this.Root;
            foreach(string key in path){node=node.Child(key);}
            return node;
        }
    }
}
