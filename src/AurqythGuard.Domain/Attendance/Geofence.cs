using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Attendance;
public sealed class Geofence : Entity
{
    private Geofence() { }
    public Geofence(Guid tenantId, Guid branchId, double latitude, double longitude, double radiusMeters, double maxAccuracyMeters)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty) throw new ArgumentException("Tenant and branch required.");
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180) throw new ArgumentOutOfRangeException(nameof(latitude));
        if (radiusMeters is < 10 or > 10000 || maxAccuracyMeters is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(radiusMeters));
        TenantId=tenantId; BranchId=branchId; Latitude=latitude; Longitude=longitude; RadiusMeters=radiusMeters; MaxAccuracyMeters=maxAccuracyMeters; IsEnabled=true;
    }
    public Guid TenantId{get;private set;} public Guid BranchId{get;private set;} public double Latitude{get;private set;} public double Longitude{get;private set;}
    public double RadiusMeters{get;private set;} public double MaxAccuracyMeters{get;private set;} public bool IsEnabled{get;private set;}
    public bool AlertEnabled{get;private set;} public double AlertMinimumOutsideMeters{get;private set;}=25; public int AlertCooldownMinutes{get;private set;}=30;
    public void ConfigureAlerts(bool enabled,double minimumOutsideMeters,int cooldownMinutes){if(!double.IsFinite(minimumOutsideMeters)||minimumOutsideMeters is <0 or >10000)throw new ArgumentOutOfRangeException(nameof(minimumOutsideMeters));if(cooldownMinutes is <1 or >1440)throw new ArgumentOutOfRangeException(nameof(cooldownMinutes));AlertEnabled=enabled;AlertMinimumOutsideMeters=minimumOutsideMeters;AlertCooldownMinutes=cooldownMinutes;Touch();}
    public void Disable(){IsEnabled=false;Touch();}
    public bool Contains(double latitude,double longitude,double accuracyMeters)
        => accuracyMeters <= MaxAccuracyMeters && DistanceMeters(Latitude,Longitude,latitude,longitude) <= RadiusMeters + accuracyMeters;
    public static double DistanceMeters(double lat1,double lon1,double lat2,double lon2)
    {
        const double earth=6371000d; var dLat=Degrees(lat2-lat1); var dLon=Degrees(lon2-lon1);
        var a=Math.Pow(Math.Sin(dLat/2),2)+Math.Cos(Degrees(lat1))*Math.Cos(Degrees(lat2))*Math.Pow(Math.Sin(dLon/2),2);
        return earth*2*Math.Atan2(Math.Sqrt(a),Math.Sqrt(1-a));
    }
    private static double Degrees(double value)=>value*Math.PI/180d;
}
