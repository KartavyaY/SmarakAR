// Smarak: reads the iPhone's thermal state for the on-screen perf readout (PerfOverlay.cs).
// 0 Nominal, 1 Fair, 2 Serious, 3 Critical (NSProcessInfoThermalState).
#import <Foundation/Foundation.h>

extern "C" int Smarak_ThermalState()
{
    return (int)[[NSProcessInfo processInfo] thermalState];
}
