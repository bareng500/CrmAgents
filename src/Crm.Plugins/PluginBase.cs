using System;
using System.Globalization;
using System.ServiceModel;
using Microsoft.Xrm.Sdk;

namespace Crm.Plugins
{
    /// <summary>
    /// Plugin pipeline aşamaları (sdkmessageprocessingstep.stage).
    /// </summary>
    public static class PluginStage
    {
        public const int PreValidation = 10;
        public const int PreOperation = 20;
        public const int PostOperation = 40;
    }

    /// <summary>
    /// Tüm plugin'lerin türediği temel sınıf. Servisleri hazırlar, izleme (trace) yazar ve
    /// beklenmeyen hataları kullanıcıya anlamlı bir InvalidPluginExecutionException olarak döndürür.
    /// Plugin örnekleri CRM tarafından önbelleğe alınır ve iş parçacıkları arasında paylaşılır:
    /// türeyen sınıflarda değiştirilebilir alan (field) TUTMAYIN.
    /// </summary>
    public abstract class PluginBase : IPlugin
    {
        protected PluginBase(Type pluginType)
            : this(pluginType, null, null)
        {
        }

        protected PluginBase(Type pluginType, string unsecureConfiguration, string secureConfiguration)
        {
            PluginClassName = pluginType?.Name ?? GetType().Name;
            UnsecureConfiguration = unsecureConfiguration;
            SecureConfiguration = secureConfiguration;
        }

        protected string PluginClassName { get; }

        /// <summary>Plugin adımının güvenli olmayan yapılandırması (Plugin Registration Tool).</summary>
        protected string UnsecureConfiguration { get; }

        /// <summary>Plugin adımının güvenli yapılandırması (yalnızca sistem yöneticileri görebilir).</summary>
        protected string SecureConfiguration { get; }

        public void Execute(IServiceProvider serviceProvider)
        {
            if (serviceProvider == null)
                throw new InvalidPluginExecutionException("serviceProvider null.");

            var context = new LocalPluginContext(serviceProvider);
            var ctx = context.PluginExecutionContext;

            context.Trace(string.Format(CultureInfo.InvariantCulture,
                "{0} başladı. Mesaj: {1}, Varlık: {2}, Aşama: {3}, Mod: {4}, Derinlik: {5}, Korelasyon: {6}",
                PluginClassName, ctx.MessageName, ctx.PrimaryEntityName, ctx.Stage, ctx.Mode, ctx.Depth, ctx.CorrelationId));

            try
            {
                ExecuteCrmPlugin(context);
            }
            catch (InvalidPluginExecutionException)
            {
                // Kullanıcıya gösterilecek iş kuralı hatası: olduğu gibi ilet.
                throw;
            }
            catch (FaultException<OrganizationServiceFault> ex)
            {
                context.Trace("OrganizationServiceFault: " + ex.Detail?.Message + Environment.NewLine + ex);
                throw new InvalidPluginExecutionException(
                    "İşlem sırasında bir CRM hatası oluştu (" + PluginClassName + "): " + (ex.Detail?.Message ?? ex.Message), ex);
            }
            catch (Exception ex)
            {
                context.Trace("Beklenmeyen hata: " + ex);
                throw new InvalidPluginExecutionException(
                    "İşlem sırasında beklenmeyen bir hata oluştu (" + PluginClassName + "). Lütfen sistem yöneticinize başvurun.", ex);
            }
            finally
            {
                context.Trace(PluginClassName + " bitti.");
            }
        }

        /// <summary>Plugin iş mantığı.</summary>
        protected abstract void ExecuteCrmPlugin(LocalPluginContext context);
    }

    /// <summary>
    /// Plugin çalışma bağlamı ve sık kullanılan yardımcılar.
    /// </summary>
    public sealed class LocalPluginContext
    {
        public LocalPluginContext(IServiceProvider serviceProvider)
        {
            ServiceProvider = serviceProvider;
            PluginExecutionContext = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            TracingService = (ITracingService)serviceProvider.GetService(typeof(ITracingService));

            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            OrganizationService = factory.CreateOrganizationService(PluginExecutionContext.UserId);
            SystemOrganizationService = factory.CreateOrganizationService(null);
        }

        public IServiceProvider ServiceProvider { get; }
        public IPluginExecutionContext PluginExecutionContext { get; }
        public ITracingService TracingService { get; }

        /// <summary>Plugin'i tetikleyen kullanıcının yetkileriyle çalışan servis.</summary>
        public IOrganizationService OrganizationService { get; }

        /// <summary>SYSTEM yetkileriyle çalışan servis. Yalnızca gerçekten gerektiğinde kullanın.</summary>
        public IOrganizationService SystemOrganizationService { get; }

        /// <summary>Create/Update mesajlarında hedef kayıt (yalnızca gönderilen alanları içerir).</summary>
        public Entity Target
        {
            get
            {
                return PluginExecutionContext.InputParameters.Contains("Target")
                    ? PluginExecutionContext.InputParameters["Target"] as Entity
                    : null;
            }
        }

        /// <summary>Delete, Assign, SetState gibi mesajlarda hedef referans.</summary>
        public EntityReference TargetReference
        {
            get
            {
                return PluginExecutionContext.InputParameters.Contains("Target")
                    ? PluginExecutionContext.InputParameters["Target"] as EntityReference
                    : null;
            }
        }

        public Entity GetPreImage(string imageName)
        {
            return PluginExecutionContext.PreEntityImages.Contains(imageName)
                ? PluginExecutionContext.PreEntityImages[imageName]
                : null;
        }

        public Entity GetPostImage(string imageName)
        {
            return PluginExecutionContext.PostEntityImages.Contains(imageName)
                ? PluginExecutionContext.PostEntityImages[imageName]
                : null;
        }

        /// <summary>
        /// Alanın güncel değerini döndürür: Target'ta varsa oradan (yeni değer), yoksa PreImage'dan (eski değer).
        /// Update mesajlarında Target yalnızca değişen alanları içerdiği için gereklidir.
        /// </summary>
        public T GetCurrentValue<T>(string attributeName, string preImageName)
        {
            var target = Target;
            if (target != null && target.Contains(attributeName))
                return target.GetAttributeValue<T>(attributeName);

            var image = GetPreImage(preImageName);
            return image != null ? image.GetAttributeValue<T>(attributeName) : default(T);
        }

        public bool IsMessage(string messageName)
        {
            return string.Equals(PluginExecutionContext.MessageName, messageName, StringComparison.OrdinalIgnoreCase);
        }

        public void Trace(string message)
        {
            if (TracingService == null || string.IsNullOrEmpty(message)) return;
            TracingService.Trace(message);
        }
    }
}
