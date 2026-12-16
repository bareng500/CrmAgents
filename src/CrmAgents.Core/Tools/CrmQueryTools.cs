using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using CrmAgents.Core.Crm;
using Microsoft.Xrm.Sdk.Query;

namespace CrmAgents.Core.Tools
{
    /// <summary>Salt okunur FetchXML sorgusu çalıştıran araçların ortak tabanı.</summary>
    public abstract class FetchToolBase : IAgentTool
    {
        public abstract string Name { get; }
        public abstract string Description { get; }
        public abstract ToolSchema Schema { get; }
        public virtual ToolPermission Permission => ToolPermission.CrmQueryData;
        public abstract Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken);

        /// <summary>
        /// FetchXML'i çalıştırır. Kayıt sayısı erişim profilindeki 'enFazlaKayit' ile sınırlandırılır.
        /// FetchExpression yalnızca okuma yapar; CRM'de değişiklik yapılamaz.
        /// </summary>
        protected static Task<string> RunFetchAsync(ToolContext context, string fetchXml, CancellationToken cancellationToken)
        {
            var max = context.Guard.MaxRecords;
            var doc = PrepareFetch(fetchXml, max);

            return Task.Run(() => context.RequireCrm().Execute(service =>
            {
                var result = service.RetrieveMultiple(new FetchExpression(doc.ToString(SaveOptions.DisableFormatting)));
                var rows = LimitRows(CrmFormat.Rows(result), max, out var truncated);
                return CrmFormat.ToJson(new
                {
                    entity = result.EntityName,
                    count = rows.Count,
                    moreRecords = result.MoreRecords || truncated,
                    limit = max,
                    rows,
                });
            }), cancellationToken);
        }

        /// <summary>
        /// FetchXML'i ayrıştırır ve kayıt sınırını uygular: 'top' kaldırılır, 'count' en fazla
        /// <paramref name="max"/> olur (geçersiz veya pozitif olmayan değerler de <paramref name="max"/> sayılır),
        /// her zaman ilk sayfa istenir. Aggregate sorgularda CRM sayfalamayı desteklemediği için öznitelikler
        /// değiştirilmez; onların satırları <see cref="LimitRows"/> ile kırpılır.
        /// </summary>
        internal static XDocument PrepareFetch(string fetchXml, int max)
        {
            if (string.IsNullOrWhiteSpace(fetchXml))
                throw new ToolException("FetchXML boş olamaz.");

            XDocument doc;
            try
            {
                doc = XDocument.Parse(fetchXml);
            }
            catch (XmlException ex)
            {
                throw new ToolException("FetchXML geçersiz: " + ex.Message);
            }

            var fetch = doc.Root;
            if (fetch == null || fetch.Name.LocalName != "fetch")
                throw new ToolException("Kök eleman <fetch> olmalıdır.");

            if (!IsAggregate(fetch))
            {
                fetch.SetAttributeValue("top", null);
                var count = int.TryParse((string)fetch.Attribute("count"), out var c) ? c : 0;
                if (count < 1 || count > max)
                    fetch.SetAttributeValue("count", max);
                fetch.SetAttributeValue("page", 1);
            }

            return doc;
        }

        /// <summary>
        /// Ajana dönecek satırları sınırlar. Aggregate sorgular (ör. groupby ile e-posta adresi başına sayım)
        /// 'count' ile sınırlanamadığından, kişisel veri sınırı ('enFazlaKayit') burada da uygulanır.
        /// </summary>
        internal static List<T> LimitRows<T>(List<T> rows, int max, out bool truncated)
        {
            truncated = rows.Count > max;
            return truncated ? rows.GetRange(0, max) : rows;
        }

        private static bool IsAggregate(XElement fetch)
            => string.Equals((string)fetch.Attribute("aggregate"), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>crm_fetchxml_query: serbest salt okunur FetchXML sorgusu.</summary>
    public sealed class CrmFetchXmlQueryTool : FetchToolBase
    {
        public override string Name => "crm_fetchxml_query";
        public override string Description =>
            "CRM'de salt okunur bir FetchXML sorgusu çalıştırır. Dönen kayıt sayısı erişim profilindeki sınırla kısıtlanır. " +
            "Örnek veri, mevcut yapılandırma (ör. publisher, sdkmessage) veya kayıt sayısı (aggregate) görmek için kullan. " +
            "Kişisel verileri çıktı dokümanlarına kopyalama.";
        public override ToolSchema Schema { get; } = new ToolSchema()
            .String("fetchxml", "Tam FetchXML, örn. <fetch><entity name='account'><attribute name='name'/></entity></fetch>", required: true);

        public override Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
            => RunFetchAsync(context, args.GetString("fetchxml"), cancellationToken);
    }

    /// <summary>crm_list_plugin_steps: kayıtlı özel plugin adımlarını listeler.</summary>
    public sealed class CrmListPluginStepsTool : FetchToolBase
    {
        public override string Name => "crm_list_plugin_steps";
        public override string Description =>
            "CRM'e kayıtlı özel (sistem dışı) plugin adımlarını listeler: mesaj, varlık, aşama, mod, sıra (rank), filtreleme alanları, plugin sınıfı. " +
            "Yeni plugin tasarlamadan önce aynı varlık/mesaj üzerindeki mevcut adımları görmek ve çakışmayı önlemek için kullan.";
        public override ToolSchema Schema { get; } = new ToolSchema()
            .String("entity", "Varlık mantıksal adı ile süz (örn. 'account'). Boşsa tüm özel adımlar.")
            .String("message", "Mesaj adı ile süz (örn. 'Create', 'Update').");

        public override Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var entity = args.GetString("entity", required: false);
            var message = args.GetString("message", required: false);

            var entityFilter = string.IsNullOrWhiteSpace(entity) ? string.Empty
                : "<filter><condition attribute='primaryobjecttypecode' operator='eq' value='" + CrmFormat.Xml(entity.Trim().ToLowerInvariant()) + "'/></filter>";
            var messageFilter = string.IsNullOrWhiteSpace(message) ? string.Empty
                : "<filter><condition attribute='name' operator='eq' value='" + CrmFormat.Xml(message.Trim()) + "'/></filter>";

            var fetch =
                "<fetch>" +
                "<entity name='sdkmessageprocessingstep'>" +
                "<attribute name='name'/><attribute name='stage'/><attribute name='mode'/><attribute name='rank'/>" +
                "<attribute name='filteringattributes'/><attribute name='statecode'/><attribute name='asyncautodelete'/>" +
                "<filter><condition attribute='customizationlevel' operator='eq' value='1'/></filter>" +
                "<link-entity name='sdkmessage' from='sdkmessageid' to='sdkmessageid' alias='mesaj'><attribute name='name'/>" + messageFilter + "</link-entity>" +
                "<link-entity name='sdkmessagefilter' from='sdkmessagefilterid' to='sdkmessagefilterid' alias='varlik' link-type='" + (entityFilter.Length > 0 ? "inner" : "outer") + "'>" +
                "<attribute name='primaryobjecttypecode'/>" + entityFilter + "</link-entity>" +
                "<link-entity name='plugintype' from='plugintypeid' to='eventhandler' alias='sinif' link-type='outer'>" +
                "<attribute name='typename'/><attribute name='assemblyname'/></link-entity>" +
                "<order attribute='name'/>" +
                "</entity></fetch>";

            return RunFetchAsync(context, fetch, cancellationToken);
        }
    }

    /// <summary>crm_list_processes: iş akışı, eylem, iş kuralı ve BPF tanımlarını listeler.</summary>
    public sealed class CrmListProcessesTool : FetchToolBase
    {
        public override string Name => "crm_list_processes";
        public override string Description =>
            "CRM'deki süreç tanımlarını (klasik workflow, action, iş kuralı, iş süreci akışı) listeler: ad, kategori, varlık, " +
            "durum, mod, kapsam ve tetikleyiciler. Yeni workflow tasarlamadan önce aynı varlıktaki mevcut süreçleri görmek için kullan.";
        public override ToolSchema Schema { get; } = new ToolSchema()
            .String("entity", "Birincil varlık mantıksal adı ile süz (örn. 'quote').")
            .Enum("category", "Süreç kategorisi (varsayılan: tümü).", new[] { "workflow", "action", "business_rule", "bpf", "all" });

        public override Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var entity = args.GetString("entity", required: false);
            var category = (args.GetString("category", required: false) ?? "all").ToLowerInvariant();

            string categoryCondition;
            switch (category)
            {
                case "workflow": categoryCondition = "<condition attribute='category' operator='eq' value='0'/>"; break;
                case "business_rule": categoryCondition = "<condition attribute='category' operator='eq' value='2'/>"; break;
                case "action": categoryCondition = "<condition attribute='category' operator='eq' value='3'/>"; break;
                case "bpf": categoryCondition = "<condition attribute='category' operator='eq' value='4'/>"; break;
                default: categoryCondition = "<condition attribute='category' operator='in'><value>0</value><value>2</value><value>3</value><value>4</value></condition>"; break;
            }

            var entityCondition = string.IsNullOrWhiteSpace(entity) ? string.Empty
                : "<condition attribute='primaryentity' operator='eq' value='" + CrmFormat.Xml(entity.Trim().ToLowerInvariant()) + "'/>";

            var fetch =
                "<fetch>" +
                "<entity name='workflow'>" +
                "<attribute name='name'/><attribute name='uniquename'/><attribute name='category'/><attribute name='primaryentity'/>" +
                "<attribute name='statecode'/><attribute name='mode'/><attribute name='scope'/><attribute name='ondemand'/>" +
                "<attribute name='triggeroncreate'/><attribute name='triggerondelete'/><attribute name='triggeronupdateattributelist'/>" +
                "<attribute name='ismanaged'/><attribute name='modifiedon'/>" +
                "<filter>" +
                "<condition attribute='type' operator='eq' value='1'/>" +
                categoryCondition + entityCondition +
                "</filter>" +
                "<order attribute='name'/>" +
                "</entity></fetch>";

            return RunFetchAsync(context, fetch, cancellationToken);
        }
    }
}
