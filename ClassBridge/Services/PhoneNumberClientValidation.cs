using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using Microsoft.AspNetCore.Mvc.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.Localization;

namespace ClassBridge.Services;

// Lets Razor Pages check [PhoneNumber] in the browser: it emits the same
// data-val-regex attributes as [RegularExpression], which jQuery unobtrusive
// validation already understands. Other attributes keep the default adapters.
public sealed class PhoneNumberClientValidation : IValidationAttributeAdapterProvider
{
    private readonly ValidationAttributeAdapterProvider _defaults = new();

    public IAttributeAdapter? GetAttributeAdapter(ValidationAttribute attribute, IStringLocalizer? stringLocalizer) =>
        attribute is PhoneNumberAttribute phone
            ? new Adapter(phone, stringLocalizer)
            : _defaults.GetAttributeAdapter(attribute, stringLocalizer);

    private sealed class Adapter(PhoneNumberAttribute attribute, IStringLocalizer? localizer)
        : AttributeAdapterBase<PhoneNumberAttribute>(attribute, localizer)
    {
        public override void AddValidation(ClientModelValidationContext context)
        {
            MergeAttribute(context.Attributes, "data-val", "true");
            MergeAttribute(context.Attributes, "data-val-regex", GetErrorMessage(context));
            MergeAttribute(context.Attributes, "data-val-regex-pattern", PhoneNumberAttribute.Pattern);
        }

        public override string GetErrorMessage(ModelValidationContextBase validationContext) =>
            GetErrorMessage(validationContext.ModelMetadata, validationContext.ModelMetadata.GetDisplayName());
    }
}
