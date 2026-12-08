using System;
using System.Activities;
using System.ServiceModel;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Workflow;

namespace Crm.Workflows
{
    /// <summary>
    /// Tüm custom workflow activity'lerin türediği temel sınıf. Servisleri hazırlar, izleme yazar ve
    /// hataları süreç tasarımcısında okunabilir bir InvalidPluginExecutionException olarak döndürür.
    /// Aktivite örnekleri paylaşılabilir: sınıfta durum (field) TUTMAYIN; girdi/çıktılar InArgument/OutArgument ile taşınır.
    /// </summary>
    public abstract class WorkflowActivityBase : CodeActivity
    {
        protected override void Execute(CodeActivityContext executionContext)
        {
            if (executionContext == null)
                throw new InvalidPluginExecutionException("executionContext null.");

            var context = new LocalWorkflowContext(executionContext);
            var name = GetType().Name;
            context.Trace(name + " başladı. Varlık: " + context.WorkflowContext.PrimaryEntityName
                          + ", Kayıt: " + context.WorkflowContext.PrimaryEntityId
                          + ", Derinlik: " + context.WorkflowContext.Depth);

            try
            {
                ExecuteCrmWorkflowActivity(executionContext, context);
            }
            catch (InvalidPluginExecutionException)
            {
                throw;
            }
            catch (FaultException<OrganizationServiceFault> ex)
            {
                context.Trace("OrganizationServiceFault: " + ex.Detail?.Message + Environment.NewLine + ex);
                throw new InvalidPluginExecutionException(name + " CRM hatası: " + (ex.Detail?.Message ?? ex.Message), ex);
            }
            catch (Exception ex)
            {
                context.Trace("Beklenmeyen hata: " + ex);
                throw new InvalidPluginExecutionException(name + " beklenmeyen bir hata verdi: " + ex.Message, ex);
            }
            finally
            {
                context.Trace(name + " bitti.");
            }
        }

        protected abstract void ExecuteCrmWorkflowActivity(CodeActivityContext executionContext, LocalWorkflowContext context);
    }

    /// <summary>Workflow çalışma bağlamı.</summary>
    public sealed class LocalWorkflowContext
    {
        public LocalWorkflowContext(CodeActivityContext executionContext)
        {
            WorkflowContext = executionContext.GetExtension<IWorkflowContext>();
            TracingService = executionContext.GetExtension<ITracingService>();

            var factory = executionContext.GetExtension<IOrganizationServiceFactory>();
            OrganizationService = factory.CreateOrganizationService(WorkflowContext.UserId);
        }

        public IWorkflowContext WorkflowContext { get; }
        public IOrganizationService OrganizationService { get; }
        public ITracingService TracingService { get; }

        public EntityReference PrimaryEntity
        {
            get { return new EntityReference(WorkflowContext.PrimaryEntityName, WorkflowContext.PrimaryEntityId); }
        }

        public void Trace(string message)
        {
            if (TracingService == null || string.IsNullOrEmpty(message)) return;
            TracingService.Trace(message);
        }
    }
}
