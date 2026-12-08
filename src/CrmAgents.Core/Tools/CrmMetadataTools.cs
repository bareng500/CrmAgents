using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrmAgents.Core.Crm;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;

namespace CrmAgents.Core.Tools
{
    /// <summary>crm_list_entities: CRM'deki varlıkları (tabloları) listeler.</summary>
    public sealed class CrmListEntitiesTool : IAgentTool
    {
        public string Name => "crm_list_entities";
        public string Description =>
            "CRM'deki varlıkları (entity/tablo) mantıksal ad, görünen ad, özel/sistem bilgisiyle listeler. " +
            "Bir varlığın gerçek mantıksal adını bulmak için 'filter' ile ada göre süz.";
        public ToolPermission Permission => ToolPermission.CrmReadMetadata;
        public ToolSchema Schema { get; } = new ToolSchema()
            .String("filter", "Mantıksal veya görünen adda geçen metin (büyük/küçük harf duyarsız). Örn. 'account', 'teklif'.")
            .Boolean("only_custom", "Yalnızca özel varlıklar (varsayılan false).");

        public Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var filter = args.GetString("filter", required: false);
            var onlyCustom = args.GetBool("only_custom", false);

            return Task.Run(() => context.RequireCrm().Execute(service =>
            {
                var response = (RetrieveAllEntitiesResponse)service.Execute(new RetrieveAllEntitiesRequest
                {
                    EntityFilters = EntityFilters.Entity,
                    RetrieveAsIfPublished = true,
                });

                var entities = response.EntityMetadata
                    .Where(e => e.IsIntersect != true)
                    .Where(e => !onlyCustom || e.IsCustomEntity == true)
                    .Select(e => new
                    {
                        logicalName = e.LogicalName,
                        schemaName = e.SchemaName,
                        displayName = CrmFormat.Label(e.DisplayName),
                        isCustom = e.IsCustomEntity,
                        objectTypeCode = e.ObjectTypeCode,
                    })
                    .Where(e => string.IsNullOrWhiteSpace(filter)
                                || e.logicalName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                                || (e.displayName ?? string.Empty).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(e => e.logicalName)
                    .Take(300)
                    .ToList();

                return CrmFormat.ToJson(new { count = entities.Count, entities });
            }), cancellationToken);
        }
    }

    /// <summary>crm_get_entity_metadata: bir varlığın alanlarını, seçenek kümelerini ve ilişkilerini döndürür.</summary>
    public sealed class CrmGetEntityMetadataTool : IAgentTool
    {
        public string Name => "crm_get_entity_metadata";
        public string Description =>
            "Bir varlığın alanlarını (mantıksal ad, tip, görünen ad, zorunluluk, uzunluk, seçenek değerleri, lookup hedefleri) " +
            "ve istenirse ilişkilerini döndürür. Kod veya analiz yazmadan önce alan adlarını buradan doğrula.";
        public ToolPermission Permission => ToolPermission.CrmReadMetadata;
        public ToolSchema Schema { get; } = new ToolSchema()
            .String("entity", "Varlığın mantıksal adı, örn. 'account'.", required: true)
            .Boolean("include_relationships", "1:N, N:1 ve N:N ilişkileri de döndür (varsayılan false).")
            .Boolean("only_custom_attributes", "Yalnızca özel alanlar (varsayılan false).")
            .String("attribute_filter", "Alan adında geçen metin ile süz (isteğe bağlı).");

        public Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var entity = args.GetString("entity").Trim().ToLowerInvariant();
            var includeRelationships = args.GetBool("include_relationships", false);
            var onlyCustom = args.GetBool("only_custom_attributes", false);
            var attributeFilter = args.GetString("attribute_filter", required: false);

            return Task.Run(() => context.RequireCrm().Execute(service =>
            {
                var filters = EntityFilters.Entity | EntityFilters.Attributes;
                if (includeRelationships) filters |= EntityFilters.Relationships;

                var md = ((RetrieveEntityResponse)service.Execute(new RetrieveEntityRequest
                {
                    LogicalName = entity,
                    EntityFilters = filters,
                    RetrieveAsIfPublished = true,
                })).EntityMetadata;

                var attributes = md.Attributes
                    .Where(a => a.AttributeOf == null && a.IsValidForRead != false)
                    .Where(a => !onlyCustom || a.IsCustomAttribute == true)
                    .Where(a => string.IsNullOrWhiteSpace(attributeFilter)
                                || a.LogicalName.IndexOf(attributeFilter, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(a => a.LogicalName)
                    .Select(a => new
                    {
                        logicalName = a.LogicalName,
                        schemaName = a.SchemaName,
                        type = a.AttributeTypeName?.Value ?? a.AttributeType?.ToString(),
                        displayName = CrmFormat.Label(a.DisplayName),
                        required = a.RequiredLevel?.Value.ToString(),
                        isCustom = a.IsCustomAttribute,
                        maxLength = (a as StringAttributeMetadata)?.MaxLength,
                        targets = (a as LookupAttributeMetadata)?.Targets,
                        options = (a as EnumAttributeMetadata)?.OptionSet?.Options
                            .Select(o => new { value = o.Value, label = CrmFormat.Label(o.Label) })
                            .ToList(),
                    })
                    .ToList();

                object relationships = null;
                if (includeRelationships)
                {
                    relationships = new
                    {
                        oneToMany = md.OneToManyRelationships?.Select(r => new { r.SchemaName, r.ReferencingEntity, r.ReferencingAttribute }).ToList(),
                        manyToOne = md.ManyToOneRelationships?.Select(r => new { r.SchemaName, r.ReferencedEntity, r.ReferencingAttribute }).ToList(),
                        manyToMany = md.ManyToManyRelationships?.Select(r => new { r.SchemaName, r.Entity1LogicalName, r.Entity2LogicalName, r.IntersectEntityName }).ToList(),
                    };
                }

                return CrmFormat.ToJson(new
                {
                    logicalName = md.LogicalName,
                    schemaName = md.SchemaName,
                    displayName = CrmFormat.Label(md.DisplayName),
                    primaryIdAttribute = md.PrimaryIdAttribute,
                    primaryNameAttribute = md.PrimaryNameAttribute,
                    objectTypeCode = md.ObjectTypeCode,
                    ownership = md.OwnershipType?.ToString(),
                    isCustom = md.IsCustomEntity,
                    metadataId = md.MetadataId,
                    attributeCount = attributes.Count,
                    attributes,
                    relationships,
                });
            }), cancellationToken);
        }
    }
}
