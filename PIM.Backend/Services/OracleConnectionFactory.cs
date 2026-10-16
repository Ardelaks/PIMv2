using Oracle.ManagedDataAccess.Client;

namespace PIMExplorer.Services;

public interface IOracleConnectionFactory
{
    string? GetConnectionString();
    OracleConnection? CreateConnection();
}

public class OracleConnectionFactory : IOracleConnectionFactory
{
    private readonly IConfiguration _configuration;

    public OracleConnectionFactory(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public string? GetConnectionString()
    {
        var explicitConnStr = _configuration["OracleDb:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(explicitConnStr) 
            && !explicitConnStr.Contains("CHANGE_IN_ENV") 
            && !explicitConnStr.Contains("DB_USER"))
        {
            return explicitConnStr;
        }

        var host = _configuration["OracleDb:Host"] ?? "192.168.100.4";
        var port = _configuration["OracleDb:Port"] ?? "1521";
        var serviceName = _configuration["OracleDb:ServiceName"] ?? "polmhurt";
        var userId = _configuration["OracleDb:UserId"] ?? "HURT";
        var password = _configuration["OracleDb:Password"];

        if (string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        return $"Data Source=(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST={host})(PORT={port}))(CONNECT_DATA=(SERVICE_NAME={serviceName})));User Id={userId};Password={password};";
    }

    public OracleConnection? CreateConnection()
    {
        var connStr = GetConnectionString();
        if (string.IsNullOrWhiteSpace(connStr)) return null;
        return new OracleConnection(connStr);
    }
}
