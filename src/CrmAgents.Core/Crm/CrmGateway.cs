using System;
using System.Configuration;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Configuration;
using CrmAgents.Core.Tools;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Tooling.Connector;

namespace CrmAgents.Core.Crm
{
    /// <summary>
    /// Bir ajana ait CRM bağlantısı. Bağlantı ilk CRM aracı çağrıldığında kurulur (lazy).
    /// Her ajan kendi CrmServiceClient örneğini kullanır (RequireNewInstance=true önerilir);
    /// aynı ajan içindeki çağrılar sıraya alınır, çünkü CrmServiceClient eşzamanlı kullanım için
    /// tasarlanmamıştır.
    /// </summary>
    public sealed class CrmGateway : IDisposable
    {
        private readonly string _connectionName;
        private readonly RunnerSettings _settings;
        private readonly AgentLogger _log;
        private readonly object _sync = new object();
        private CrmServiceClient _client;
        private string _connectError;

        private CrmGateway(string connectionName, RunnerSettings settings, AgentLogger log)
        {
            _connectionName = connectionName;
            _settings = settings;
            _log = log;
        }

        /// <summary>Çevrimdışı modda veya profilde bağlantı adı yoksa null döner.</summary>
        public static CrmGateway Create(AccessProfile access, RunnerSettings settings, AgentLogger log)
        {
            if (settings.Offline)
            {
                log.Info("Çevrimdışı mod: CRM'e bağlanılmayacak.");
                return null;
            }
            if (access == null || string.IsNullOrWhiteSpace(access.CrmConnection))
            {
                log.Info("Erişim profilinde CRM bağlantısı tanımlı değil.");
                return null;
            }
            return new CrmGateway(access.CrmConnection, settings, log);
        }

        public bool DryRun => _settings.CrmDryRun;

        public string ConnectionName => _connectionName;

        /// <summary>CRM çağrısını bu ajanın bağlantısı üzerinden, sıralı olarak çalıştırır.</summary>
        public T Execute<T>(Func<IOrganizationService, T> action)
        {
            lock (_sync)
            {
                var service = GetService();
                try
                {
                    return action(service);
                }
                catch (System.ServiceModel.FaultException<OrganizationServiceFault> ex)
                {
                    throw new ToolException("CRM hatası: " + (ex.Detail?.Message ?? ex.Message), ex);
                }
            }
        }

        public string DescribeOrganization()
        {
            lock (_sync)
            {
                var c = (CrmServiceClient)GetService();
                return c.ConnectedOrgFriendlyName + " (" + c.ConnectedOrgUniqueName + ", v" + c.ConnectedOrgVersion + ")";
            }
        }

        private IOrganizationService GetService()
        {
            if (_client == null && _connectError == null)
                Connect();

            if (_connectError != null)
                throw new ToolException("CRM bağlantısı kurulamadı ('" + _connectionName + "'): " + _connectError);

            return _client;
        }

        private void Connect()
        {
            var entry = ConfigurationManager.ConnectionStrings[_connectionName];
            if (entry == null || string.IsNullOrWhiteSpace(entry.ConnectionString))
            {
                _connectError = "App.config içinde bu adla bir bağlantı dizesi yok.";
                return;
            }

            // Gizli bilgiler (ClientSecret, parola) App.config'e yazılmaz; %ORTAM_DEGISKENI% olarak verilir.
            var connectionString = Environment.ExpandEnvironmentVariables(entry.ConnectionString);
            if (connectionString.Contains("%"))
            {
                _connectError = "Bağlantı dizesinde çözümlenmemiş ortam değişkeni var (örn. %CRM_..._CLIENT_SECRET%). Gerekli değişkenler için ERISIMLER.md dosyasına bakın.";
                return;
            }

            try
            {
                CrmServiceClient.MaxConnectionTimeout = _settings.CrmTimeout;
                var client = new CrmServiceClient(connectionString);
                if (!client.IsReady)
                {
                    _connectError = client.LastCrmError;
                    client.Dispose();
                    return;
                }

                _client = client;
                _log.Info("CRM'e bağlanıldı: " + client.ConnectedOrgFriendlyName + " [" + _connectionName + "]" + (DryRun ? " (DryRun açık)" : ""));
            }
            catch (Exception ex)
            {
                _connectError = ex.Message;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _client?.Dispose();
                _client = null;
            }
        }
    }
}
