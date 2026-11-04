using FlightStudio.Core.Geo;
using FlightStudio.SimConnectAdapter;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class FlightPlanParserTests
{
    private const string SamplePln = """
        <?xml version="1.0" encoding="UTF-8"?>
        <SimBase.Document Type="AceXML" version="1,0">
            <FlightPlan.FlightPlan>
                <Title>KSEA to KPDX</Title>
                <FPType>VFR</FPType>
                <CruisingAlt>8500</CruisingAlt>
                <DepartureID>KSEA</DepartureID>
                <DepartureLLA>N47° 26' 56.00",W122° 18' 30.00",+000433.00</DepartureLLA>
                <DestinationID>KPDX</DestinationID>
                <DestinationLLA>N45° 35' 19.00",W122° 35' 50.00",+000031.00</DestinationLLA>
            </FlightPlan.FlightPlan>
        </SimBase.Document>
        """;

    [Fact]
    public void ParsesDepartureAndDestination()
    {
        var plan = FlightPlanParser.Parse(SamplePln);

        Assert.NotNull(plan);
        Assert.Equal("KSEA", plan.DepartureIcao);
        Assert.Equal("KPDX", plan.DestinationIcao);
        Assert.NotNull(plan.DepartureLat);
        Assert.NotNull(plan.DestinationLat);

        // KSEA → KPDX direct is roughly 110 nm.
        Assert.NotNull(plan.DirectDistanceNm);
        Assert.InRange(plan.DirectDistanceNm.Value, 100, 125);
    }

    [Fact]
    public void ParsesSouthernAndEasternHemispheres()
    {
        var lla = FlightPlanParser.ParseLla("S33° 56' 46.00\",E151° 10' 38.00\",+000021.00");
        Assert.NotNull(lla);
        Assert.InRange(lla.Value.Lat, -33.95, -33.94);
        Assert.InRange(lla.Value.Lon, 151.17, 151.18);
    }

    [Fact]
    public void Parses2024PlanWithoutCoordinates()
    {
        // MSFS 2024 CUSTOMFLIGHT.PLN files contain only airport IDs (no LLA elements).
        const string pln = """
            <?xml version="1.0" encoding="UTF-8"?>
            <SimBase.Document>
                <FlightPlan.FlightPlan>
                    <DepartureID>YHBA</DepartureID>
                    <DestinationID>YBBN</DestinationID>
                    <Title>YHBA - YBBN</Title>
                    <FPType>VFR</FPType>
                </FlightPlan.FlightPlan>
            </SimBase.Document>
            """;

        var plan = FlightPlanParser.Parse(pln);

        Assert.NotNull(plan);
        Assert.Equal("YHBA", plan.DepartureIcao);
        Assert.Equal("YBBN", plan.DestinationIcao);
        Assert.Null(plan.DepartureLat);
        Assert.Null(plan.DirectDistanceNm);
    }

    [Fact]
    public void ReturnsNullForInvalidContent()
    {
        Assert.Null(FlightPlanParser.Parse("not xml at all"));
        Assert.Null(FlightPlanParser.Parse("<root><nothing/></root>"));
        Assert.Null(FlightPlanParser.ParseFile(@"C:\does\not\exist.pln"));
    }

    [Fact]
    public void ParseFileReadsFromDisk()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fs-test-{Guid.NewGuid():N}.pln");
        try
        {
            File.WriteAllText(path, SamplePln);
            var plan = FlightPlanParser.ParseFile(path);
            Assert.NotNull(plan);
            Assert.Equal("KPDX", plan.DestinationIcao);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class GeoMathTests
{
    [Fact]
    public void ZeroDistanceForSamePoint()
    {
        Assert.Equal(0, GeoMath.DistanceNm(47.449, -122.309, 47.449, -122.309), 3);
    }

    [Fact]
    public void KnownRouteDistances()
    {
        // KSEA → KPDX ≈ 110 nm
        Assert.InRange(GeoMath.DistanceNm(47.449, -122.309, 45.588, -122.597), 100, 125);

        // KJFK → EGLL ≈ 2990 nm
        Assert.InRange(GeoMath.DistanceNm(40.639, -73.778, 51.470, -0.454), 2900, 3050);
    }
}
