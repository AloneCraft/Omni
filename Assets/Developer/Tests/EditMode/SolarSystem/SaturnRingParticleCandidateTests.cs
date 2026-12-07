using System;
using NUnit.Framework;
using Omni.SolarSystem.Candidate;
using UnityEngine;

namespace Omni.SolarSystem.Tests
{
    /// <summary>土星環の固定tileを移動観測したときの位置・ID・安全境界を検査する候補。未実行。</summary>
    public sealed class SaturnRingParticleCandidateTests
    {
        [Test]
        public void SurvivingRocksRetainWorldLocationAndIdentityAcrossCameraMovement()
        {
            const double x=100000000, y=24, z=0;
            long tx=SaturnRingLocalPatchLayout.TileIndex(x);
            int compared=0;
            for(long a=tx-3;a<=tx+3;a++)for(long b=-3;b<=3;b++)
            {
                var before=SaturnRingLocalPatchLayout.BuildTile(a,b,x,z,y);
                var after=SaturnRingLocalPatchLayout.BuildTile(a,b,x+2,z+1,y);
                foreach(var p in before)foreach(var q in after)
                {
                    Vector3 difference=q.CameraRelativePositionMeters+new Vector3(2,0,1)-p.CameraRelativePositionMeters;
                    if(difference.magnitude>0.00002f)continue;
                    Assert.That(q.StableId,Is.EqualTo(p.StableId));
                    Assert.That(q.RadiusMeters,Is.EqualTo(p.RadiusMeters));
                    Assert.That(q.Tint,Is.EqualTo(p.Tint));compared++;
                }
            }
            Assert.That(compared,Is.GreaterThan(0));
        }

        [Test]
        public void NearLayerRespectsSizeRingPlaneAndSurfaceClearance()
        {
            const double x=100000000, y=24;
            long tx=SaturnRingLocalPatchLayout.TileIndex(x);int count=0;
            for(long a=tx-3;a<=tx+3;a++)for(long b=-3;b<=3;b++)
            foreach(var rock in SaturnRingLocalPatchLayout.BuildTile(a,b,x,0,y))
            {
                Assert.That(Math.Abs(rock.CameraRelativePositionMeters.y+y),Is.LessThanOrEqualTo(2.00001));
                Assert.That(rock.RadiusMeters,Is.InRange(.35f,3f));
                Assert.That(rock.CameraRelativePositionMeters.magnitude-rock.RadiusMeters,Is.GreaterThanOrEqualTo(4.99999f));
                Assert.That(rock.CameraRelativePositionMeters.magnitude,Is.LessThanOrEqualTo(32.00001f));
                count++;
            }
            Assert.That(count,Is.GreaterThan(0));
        }

        [Test]
        public void VisibilitySphereFadesToZeroAtHeightBoundary()
        {
            float near=SaturnRingLocalPatchLayout.EdgeFade(100000000,33.999,0,100000000,2,0);
            float boundary=SaturnRingLocalPatchLayout.EdgeFade(100000000,34,0,100000000,2,0);
            Assert.That(near,Is.InRange(0f,0.000001f));Assert.That(boundary,Is.Zero);
            Assert.That(SaturnRingLocalPatchLayout.BuildTile(6250000,0,100000000,0,34.001),Is.Empty);
        }

        [Test]
        public void LayoutRejectsNonFiniteCoordinates()
        {
            Assert.Throws<ArgumentOutOfRangeException>(()=>SaturnRingLocalPatchLayout.BuildTile(0,0,double.NaN,0,24));
            Assert.Throws<ArgumentOutOfRangeException>(()=>SaturnRingLocalPatchLayout.TileIndex(double.PositiveInfinity));
        }
    }
}
