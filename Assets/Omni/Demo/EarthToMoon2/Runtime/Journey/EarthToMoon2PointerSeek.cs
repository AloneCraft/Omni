using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.EarthToMoon2{
    /// <summary>EarthToMoon2 HUDのシークバー。キーボードから値を変更できない、ポインタ専用のシーク操作です。</summary>
    public sealed class EarthToMoon2PointerSeek:Slider{
        public Action<double> Requested;
        public Action<bool> DragChanged;
        private int m_Pointer=-1;
        public bool Dragging=>this.m_Pointer>=0;
        public EarthToMoon2PointerSeek(float duration):base(0,duration){
            this.name="JourneySeek";this.focusable=false;this.tabIndex=-1;
            this.Query<VisualElement>().ForEach(e=>{e.focusable=false;e.tabIndex=-1;});
            this.RegisterCallback<KeyDownEvent>(e=>e.StopImmediatePropagation(),TrickleDown.TrickleDown);
            this.RegisterCallback<KeyUpEvent>(e=>e.StopImmediatePropagation(),TrickleDown.TrickleDown);
            this.RegisterCallback<NavigationMoveEvent>(e=>e.StopImmediatePropagation(),TrickleDown.TrickleDown);
            this.RegisterCallback<NavigationSubmitEvent>(e=>e.StopImmediatePropagation(),TrickleDown.TrickleDown);
            this.RegisterCallback<NavigationCancelEvent>(e=>e.StopImmediatePropagation(),TrickleDown.TrickleDown);
            this.RegisterCallback<PointerDownEvent>(e=>{
                if(e.button!=0){return;}e.StopImmediatePropagation();
                this.m_Pointer=e.pointerId;this.CapturePointer(e.pointerId);this.Blur();this.DragChanged?.Invoke(true);this.SetPointer(e.position);
            },TrickleDown.TrickleDown);
            this.RegisterCallback<PointerMoveEvent>(e=>{if(!this.Dragging){return;}e.StopImmediatePropagation();this.SetPointer(e.position);},TrickleDown.TrickleDown);
            this.RegisterCallback<PointerUpEvent>(e=>{if(e.pointerId!=this.m_Pointer){return;}e.StopImmediatePropagation();this.SetPointer(e.position);this.EndDrag();},TrickleDown.TrickleDown);
            this.RegisterCallback<PointerCaptureOutEvent>(e=>this.EndDrag());
        }
        private void SetPointer(Vector3 position){
            float width=Mathf.Max(1,this.worldBound.width);float fraction=Mathf.Clamp01((position.x-this.worldBound.xMin)/width);
            float time=Mathf.Lerp(this.lowValue,this.highValue,fraction);this.SetValueWithoutNotify(time);this.Requested?.Invoke(time);
        }
        private void EndDrag(){int id=this.m_Pointer;if(id<0){return;}this.m_Pointer=-1;this.ReleasePointer(id);this.Blur();this.DragChanged?.Invoke(false);}
    }
}
