#ifndef PLANET_GPU_SMALL_ANGLE_INCLUDED
#define PLANET_GPU_SMALL_ANGLE_INCLUDED
// 組込みtan/sinは微小角の相対精度を保証せず、実GPUでは1e-7 rad付近で0になる。
// |x|<=1/8ではx^7までのTaylor展開を使う。最初の省略項は約1.7e-10以下でfloat丸めより小さい。
float PlanetTanDisplacement(float angle)
{
    if(abs(angle)<=0.125){
        precise float square=angle*angle;
        precise float scale=1+square*(1.0/3.0+square*(2.0/15.0+square*(17.0/315.0)));
        return angle*scale;
    }
    return tan(angle);
}
float2 PlanetTanDisplacement(float2 angle)
{
    return float2(PlanetTanDisplacement(angle.x),PlanetTanDisplacement(angle.y));
}
#endif
