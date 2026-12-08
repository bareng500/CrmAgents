using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrmAgents.Core.Crm;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;

namespace CrmAgents.Core.Tools
{
    /// <summary>crm_list_solutions: çözümleri ve yayıncılarını listeler.</summary>
    public sealed class CrmListSolutionsTool : FetchToolBase
    {
        public override string Name => "crm_list_solutions";
        public override string Description =>
            "CRM'deki görünür çözümleri sürüm, yönetilen/yönetilmeyen bilgisi ve yayıncı (ön ek, seçenek değeri ön eki) ile listeler.";
        public override ToolSchema Schema { get; } = new ToolSchema()
            .Boolean("include_managed", "Yönetilen çözümleri de listele (varsayılan false).");

        public override Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var includeManaged = args.GetBool("include_managed", false);
            var fetch =
                "<fetch>" +
                "<entity name='solution'>" +
                "<attribute name='uniquename'/><attribute name='friendlyname'/><attribute name='version'/>" +
                "<attribute name='ismanaged'/><attribute name='installedon'/><attribute name='description'/>" +
                "<filter><condition attribute='isvisible' operator='eq' value='1'/>" +
                (includeManaged ? string.Empty : "<condition attribute='ismanaged' operator='eq' value='0'/>") +
                "</filter>" +
                "<link-entity name='publisher' from='publisherid' to='publisherid' alias='yayinci'>" +
                "<attribute name='uniquename'/><attribute name='customizationprefix'/><attribute name='customizationoptionvalueprefix'/>" +
                "</link-entity>" +
                "<order attribute='friendlyname'/>" +
                "</entity></fetch>";
            return RunFetchAsync(context, fetch, cancellationToken);
        }
    }

    /// <summary>crm_get_solution_components: bir çözümdeki bileşenleri listeler.</summary>
    public sealed class CrmGetSolutionComponentsTool : FetchToolBase
    {
        public override string Name => "crm_get_solution_components";
        public override string Description =>
            "Bir çözümdeki bileşenleri (tip, nesne kimliği, kök bileşen davranışı) listeler. " +
            "Tip kodları: 1 Varlık, 2 Alan, 26 Görünüm, 29 Süreç, 60 Form, 61 Web Kaynağı, 91 Plugin Derlemesi, 92 Plugin Adımı.";
        public override ToolSchema Schema { get; } = new ToolSchema()
            .String("solution_unique_name", "Çözümün benzersiz adı.", required: true);

        public override Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var name = args.GetString("solution_unique_name");
            var fetch =
                "<fetch>" +
                "<entity name='solutioncomponent'>" +
                "<attribute name='componenttype'/><attribute name='objectid'/><attribute name='rootcomponentbehavior'/><attribute name='ismetadata'/>" +
                "<link-entity name='solution' from='solutionid' to='solutionid' alias='cozum'>" +
                "<filter><condition attribute='uniquename' operator='eq' value='" + CrmFormat.Xml(name) + "'/></filter>" +
                "</link-entity>" +
                "<order attribute='componenttype'/>" +
                "</entity></fetch>";
            return RunFetchAsync(context, fetch, cancellationToken);
        }
    }

    /// <summary>crm_create_solution: yayıncı ve yönetilmeyen çözüm oluşturur (yoksa).</summary>
    public sealed class CrmCreateSolutionTool : IAgentTool
    {
        public string Name => "crm_create_solution";
        public string Description =>
            "Yayıncı (publisher) ve yönetilmeyen çözümü oluşturur; zaten varsa mevcut kaydı döndürür. " +
            "DryRun açıksa CRM'de değişiklik yapmaz, yalnızca ne yapılacağını raporlar.";
        public ToolPermission Permission => ToolPermission.CrmManageSolutions;
        public ToolSchema Schema { get; } = new ToolSchema()
            .String("publisher_unique_name", "Yayıncı benzersiz adı (küçük harf, boşluksuz), örn. 'crmakademi'.", required: true)
            .String("publisher_display_name", "Yayıncı görünen adı.")
            .String("customization_prefix", "Özelleştirme ön eki (2-8 küçük harf), örn. 'crma'. Yalnızca yeni yayıncı oluşturulurken kullanılır.")
            .Integer("option_value_prefix", "Seçenek değeri ön eki (10000-99999). Yalnızca yeni yayıncı oluşturulurken kullanılır.")
            .String("solution_unique_name", "Çözüm benzersiz adı (boşluksuz), örn. 'SatisSureciIyilestirme'.", required: true)
            .String("solution_display_name", "Çözüm görünen adı.")
            .String("version", "Sürüm (major.minor.build.revision), varsayılan 1.0.0.0.")
            .String("description", "Çözüm açıklaması (talep numarasını içermesi önerilir).");

        public Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var publisherName = args.GetString("publisher_unique_name").Trim().ToLowerInvariant();
            var publisherDisplay = args.GetString("publisher_display_name", required: false) ?? publisherName;
            var prefix = args.GetString("customization_prefix", required: false);
            var optionPrefix = args.GetInt("option_value_prefix", 0);
            var solutionName = args.GetString("solution_unique_name").Trim();
            var solutionDisplay = args.GetString("solution_display_name", required: false) ?? solutionName;
            var version = args.GetString("version", required: false) ?? "1.0.0.0";
            var description = args.GetString("description", required: false);

            if (!Version.TryParse(version, out _))
                throw new ToolException("Sürüm biçimi geçersiz: " + version);

            var crm = context.RequireCrm();
            return Task.Run(() => crm.Execute(service =>
            {
                var publisher = FindByUniqueName(service, "publisher", publisherName, "customizationprefix");
                var solution = FindByUniqueName(service, "solution", solutionName, "version");

                if (crm.DryRun)
                {
                    return "[DryRun] CRM'de değişiklik yapılmadı. Plan:" + Environment.NewLine
                           + (publisher != null ? "- Yayıncı mevcut: " + publisherName + " (ön ek: " + publisher.GetAttributeValue<string>("customizationprefix") + ")"
                                                : "- Yayıncı oluşturulacak: " + publisherName + " (ön ek: " + prefix + ", seçenek ön eki: " + optionPrefix + ")") + Environment.NewLine
                           + (solution != null ? "- Çözüm mevcut: " + solutionName + " v" + solution.GetAttributeValue<string>("version")
                                               : "- Çözüm oluşturulacak: " + solutionName + " v" + version);
                }

                if (publisher == null)
                {
                    if (string.IsNullOrWhiteSpace(prefix) || optionPrefix < 10000 || optionPrefix > 99999)
                        throw new ToolException("Yeni yayıncı için customization_prefix ve 10000-99999 aralığında option_value_prefix zorunludur.");

                    var newPublisher = new Entity("publisher")
                    {
                        ["uniquename"] = publisherName,
                        ["friendlyname"] = publisherDisplay,
                        ["customizationprefix"] = prefix.Trim().ToLowerInvariant(),
                        ["customizationoptionvalueprefix"] = optionPrefix,
                    };
                    newPublisher.Id = service.Create(newPublisher);
                    publisher = newPublisher;
                    context.Log.Info("Yayıncı oluşturuldu: " + publisherName);
                }

                if (solution != null)
                    return "Çözüm zaten mevcut: " + solutionName + " (id: " + solution.Id + ", v" + solution.GetAttributeValue<string>("version") + ")";

                var newSolution = new Entity("solution")
                {
                    ["uniquename"] = solutionName,
                    ["friendlyname"] = solutionDisplay,
                    ["publisherid"] = new EntityReference("publisher", publisher.Id),
                    ["version"] = version,
                    ["description"] = description,
                };
                var solutionId = service.Create(newSolution);
                context.Log.Info("Çözüm oluşturuldu: " + solutionName);
                return "Çözüm oluşturuldu: " + solutionName + " (id: " + solutionId + ", v" + version + ")";
            }), cancellationToken);
        }

        internal static Entity FindByUniqueName(IOrganizationService service, string entity, string uniqueName, params string[] columns)
        {
            var query = new QueryExpression(entity) { ColumnSet = new ColumnSet(columns), TopCount = 1 };
            query.Criteria.AddCondition("uniquename", ConditionOperator.Equal, uniqueName);
            return service.RetrieveMultiple(query).Entities.FirstOrDefault();
        }
    }

    /// <summary>crm_add_solution_component: mevcut bir bileşeni çözüme ekler.</summary>
    public sealed class CrmAddSolutionComponentTool : IAgentTool
    {
        public string Name => "crm_add_solution_component";
        public string Description =>
            "CRM'de zaten var olan bir bileşeni yönetilmeyen çözüme ekler. Varlık (1) ve alan (2) için GUID yerine " +
            "entity / attribute mantıksal adı verilebilir. Diğer tipler (29 Süreç, 91 Plugin Derlemesi, 92 Plugin Adımı, 61 Web Kaynağı...) " +
            "için component_id zorunludur. DryRun açıksa CRM'de değişiklik yapılmaz.";
        public ToolPermission Permission => ToolPermission.CrmManageSolutions;
        public ToolSchema Schema { get; } = new ToolSchema()
            .String("solution_unique_name", "Hedef çözümün benzersiz adı.", required: true)
            .Integer("component_type", "Bileşen tipi kodu (1 Varlık, 2 Alan, 26 Görünüm, 29 Süreç, 60 Form, 61 Web Kaynağı, 91 Plugin Derlemesi, 92 Plugin Adımı).", required: true)
            .String("component_id", "Bileşenin GUID'i (varlık/alan için isteğe bağlı).")
            .String("entity", "Varlık mantıksal adı (tip 1 ve 2 için).")
            .String("attribute", "Alan mantıksal adı (tip 2 için).")
            .Boolean("add_required_components", "Bağımlı bileşenleri de ekle (varsayılan false).")
            .Boolean("include_subcomponents", "Varlık eklerken tüm alt bileşenleri (alan, form, görünüm) de ekle (varsayılan false — yalnızca gerekenleri ayrıca ekle).");

        public Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var solutionName = args.GetString("solution_unique_name");
            var componentType = args.GetInt("component_type", 0, required: true);
            var componentId = args.GetGuid("component_id");
            var entity = args.GetString("entity", required: false);
            var attribute = args.GetString("attribute", required: false);
            var addRequired = args.GetBool("add_required_components", false);
            var includeSub = args.GetBool("include_subcomponents", false);

            var crm = context.RequireCrm();
            return Task.Run(() => crm.Execute(service =>
            {
                if (componentId == null)
                    componentId = ResolveMetadataId(service, componentType, entity, attribute);

                var label = "tip " + componentType + ", id " + componentId + (entity != null ? " (" + entity + (attribute != null ? "." + attribute : "") + ")" : "");

                if (crm.DryRun)
                    return "[DryRun] Çözüme eklenecekti: " + solutionName + " ← " + label;

                var request = new AddSolutionComponentRequest
                {
                    SolutionUniqueName = solutionName,
                    ComponentType = componentType,
                    ComponentId = componentId.Value,
                    AddRequiredComponents = addRequired,
                };
                if (componentType == 1)
                    request.DoNotIncludeSubcomponents = !includeSub;

                service.Execute(request);
                context.Log.Info("Çözüme eklendi: " + solutionName + " ← " + label);
                return "Eklendi: " + solutionName + " ← " + label;
            }), cancellationToken);
        }

        private static Guid ResolveMetadataId(IOrganizationService service, int componentType, string entity, string attribute)
        {
            if (string.IsNullOrWhiteSpace(entity))
                throw new ToolException("component_id verilmediğinde 'entity' zorunludur (yalnızca tip 1 ve 2 için).");

            if (componentType == 1)
            {
                var md = ((RetrieveEntityResponse)service.Execute(new RetrieveEntityRequest
                {
                    LogicalName = entity.Trim().ToLowerInvariant(),
                    EntityFilters = EntityFilters.Entity,
                })).EntityMetadata;
                return md.MetadataId ?? throw new ToolException("Varlık MetadataId bulunamadı: " + entity);
            }

            if (componentType == 2)
            {
                if (string.IsNullOrWhiteSpace(attribute))
                    throw new ToolException("Tip 2 (alan) için 'attribute' zorunludur.");
                var md = ((RetrieveAttributeResponse)service.Execute(new RetrieveAttributeRequest
                {
                    EntityLogicalName = entity.Trim().ToLowerInvariant(),
                    LogicalName = attribute.Trim().ToLowerInvariant(),
                })).AttributeMetadata;
                return md.MetadataId ?? throw new ToolException("Alan MetadataId bulunamadı: " + entity + "." + attribute);
            }

            throw new ToolException("Bu bileşen tipi için component_id zorunludur: " + componentType);
        }
    }

    /// <summary>crm_export_solution: çözümü zip olarak dışa aktarır.</summary>
    public sealed class CrmExportSolutionTool : IAgentTool
    {
        public string Name => "crm_export_solution";
        public string Description =>
            "Bir çözümü zip dosyası olarak dışa aktarır ve ajanın yazılabilir klasörüne kaydeder. " +
            "CRM'de değişiklik yapmaz; büyük çözümlerde birkaç dakika sürebilir.";
        public ToolPermission Permission => ToolPermission.CrmExportSolutions;
        public ToolSchema Schema { get; } = new ToolSchema()
            .String("solution_unique_name", "Çözüm benzersiz adı.", required: true)
            .Boolean("managed", "Yönetilen (managed) olarak dışa aktar (varsayılan false).")
            .String("output_folder", "Kaydedilecek klasör (köke göre), varsayılan 'cozum/paketler'.");

        public Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var name = args.GetString("solution_unique_name").Trim();
            var managed = args.GetBool("managed", false);
            var folder = args.GetString("output_folder", required: false) ?? "cozum/paketler";

            var relativeFile = folder.TrimEnd('/', '\\') + "/" + name + (managed ? "_managed" : string.Empty) + ".zip";
            var fullPath = context.Guard.ResolveForWrite(relativeFile);

            var crm = context.RequireCrm();
            return Task.Run(() =>
            {
                var bytes = crm.Execute(service =>
                {
                    var response = (ExportSolutionResponse)service.Execute(new ExportSolutionRequest
                    {
                        SolutionName = name,
                        Managed = managed,
                    });
                    return response.ExportSolutionFile;
                });

                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                File.WriteAllBytes(fullPath, bytes);
                var relative = context.Guard.ToRelative(fullPath);
                context.RecordWrite(relative);
                context.Log.Info("Çözüm dışa aktarıldı: " + relative);
                return "Dışa aktarıldı: " + relative + " (" + bytes.Length / 1024 + " KB, " + (managed ? "yönetilen" : "yönetilmeyen") + ")";
            }, cancellationToken);
        }
    }
}
