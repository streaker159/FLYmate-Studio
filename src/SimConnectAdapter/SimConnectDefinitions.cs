using System.Runtime.InteropServices;
using Microsoft.FlightSimulator.SimConnect;

namespace FlightStudio.SimConnectAdapter;

/// <summary>
/// The flat data structure SimConnect fills for every telemetry update.
/// Field order MUST match the AddToDataDefinition calls exactly.
/// All numeric values are requested as FLOAT64; booleans arrive as 0/1.
/// </summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
internal struct SimTelemetryStruct
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
    public string Title;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
    public string AtcModel;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
    public string AtcId;

    public double NumberOfEngines;
    public double AirspeedIndicatedKnots;
    public double AirspeedTrueKnots;
    public double GroundSpeedKnots;
    public double IndicatedAltitudeFeet;
    public double AltAboveGroundFeet;
    public double VerticalSpeedFpm;
    public double HeadingTrueDegrees;
    public double HeadingMagneticDegrees;
    public double PitchDegrees;
    public double BankDegrees;
    public double LatitudeDegrees;
    public double LongitudeDegrees;
    public double SimOnGround;
    public double FuelTotalQuantityGallons;
    public double FuelTotalCapacityGallons;
    public double Engine1Combustion;
    public double GearHandlePosition;
    public double FlapsHandlePercent;
    public double ParkingBrakePosition;
    public double AutopilotMaster;
    public double AmbientWindDirectionDegrees;
    public double AmbientWindVelocityKnots;
    public double AmbientTemperatureCelsius;
    public double LocalTimeSeconds;
    public double ZuluTimeSeconds;
    public double SeatbeltSignOn;
}

internal static class SimConnectDefinitions
{
    public enum Definitions { Telemetry = 1, AirportFacility = 2, CameraState = 3 }

    public enum Requests { Telemetry = 1, FlightPlanState = 2, DepartureAirport = 3, DestinationAirport = 4 }

    public enum SystemEvents { FlightPlanActivated = 100, FlightPlanDeactivated = 101, FlightLoaded = 102 }

    /// <summary>
    /// Registers every sim variable in the exact order of <see cref="SimTelemetryStruct"/>.
    /// Variable names and units follow the official MSFS 2024 SimVar documentation.
    /// </summary>
    public static void RegisterTelemetryDefinition(SimConnect sim)
    {
        const SIMCONNECT_DATATYPE F64 = SIMCONNECT_DATATYPE.FLOAT64;
        var def = Definitions.Telemetry;

        sim.AddToDataDefinition(def, "TITLE", null, SIMCONNECT_DATATYPE.STRING256, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "ATC MODEL", null, SIMCONNECT_DATATYPE.STRING64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "ATC ID", null, SIMCONNECT_DATATYPE.STRING64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "NUMBER OF ENGINES", "number", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "AIRSPEED INDICATED", "knots", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "AIRSPEED TRUE", "knots", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "GROUND VELOCITY", "knots", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "INDICATED ALTITUDE", "feet", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "PLANE ALT ABOVE GROUND", "feet", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "VERTICAL SPEED", "feet per minute", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "PLANE HEADING DEGREES TRUE", "degrees", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "PLANE HEADING DEGREES MAGNETIC", "degrees", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "PLANE PITCH DEGREES", "degrees", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "PLANE BANK DEGREES", "degrees", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "PLANE LATITUDE", "degrees", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "PLANE LONGITUDE", "degrees", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "SIM ON GROUND", "Bool", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "FUEL TOTAL QUANTITY", "gallons", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "FUEL TOTAL CAPACITY", "gallons", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "GENERAL ENG COMBUSTION:1", "Bool", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "GEAR HANDLE POSITION", "Bool", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "FLAPS HANDLE PERCENT", "percent", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "BRAKE PARKING POSITION", "Bool", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "AUTOPILOT MASTER", "Bool", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "AMBIENT WIND DIRECTION", "degrees", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "AMBIENT WIND VELOCITY", "knots", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "AMBIENT TEMPERATURE", "celsius", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "LOCAL TIME", "seconds", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "ZULU TIME", "seconds", F64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.AddToDataDefinition(def, "CABIN SEATBELTS ALERT SWITCH", "Bool", F64, 0, SimConnect.SIMCONNECT_UNUSED);

        sim.RegisterDataDefineStruct<SimTelemetryStruct>(def);
    }

    /// <summary>Facility definition used to resolve airport coordinates by ICAO.</summary>
    public static void RegisterAirportFacilityDefinition(SimConnect sim)
    {
        var def = Definitions.AirportFacility;
        sim.AddToFacilityDefinition(def, "OPEN AIRPORT");
        sim.AddToFacilityDefinition(def, "LATITUDE");
        sim.AddToFacilityDefinition(def, "LONGITUDE");
        sim.AddToFacilityDefinition(def, "CLOSE AIRPORT");
        sim.RegisterFacilityDataDefineStruct<AirportFacilityStruct>(SIMCONNECT_FACILITY_DATA_TYPE.AIRPORT);
    }

    /// <summary>Settable CAMERA STATE definition for viewer camera commands (spec §12, experimental).</summary>
    public static void RegisterCameraDefinition(SimConnect sim)
    {
        sim.AddToDataDefinition(Definitions.CameraState, "CAMERA STATE", "number",
            SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
        sim.RegisterDataDefineStruct<CameraStateStruct>(Definitions.CameraState);
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct CameraStateStruct
{
    public double State;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct AirportFacilityStruct
{
    public double Latitude;
    public double Longitude;
}
