using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using Microsoft.AspNetCore.Mvc.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.Localization;

namespace ClassBridge.Services;

// Lets Razor Pages check [PhoneNumber] and [EmailFormat] in the browser: they
// emit the same data-val-regex attributes as [RegularExpression], which jQuery
// unobtrusive validation already understands. The server still checks them
// on submit. Other attributes keep the default adapters.
public sealed class PatternClientValidation : IValidationAttributeAdapterProvider
{
    private readonly ValidationAttributeAdapterProvider _defaults = new();

    public IAttributeAdapter? GetAttributeAdapter(ValidationAttribute attribute, IStringLocalizer? stringLocalizer) =>
        attribute switch
        {
            PhoneNumberAttribute phone => new Adapter(phone, PhoneNumberAttribute.Pattern, stringLocalizer),
            EmailFormatAttribute email => new Adapter(email, EmailFormatAttribute.Pattern, stringLocalizer),
            _ => _defaults.GetAttributeAdapter(attribute, stringLocalizer)
        };

    private sealed class Adapter(ValidationAttribute attribute, string pattern, IStringLocalizer? localizer)
        : AttributeAdapterBase<ValidationAttribute>(attribute, localizer)
    {
        public override void AddValidation(ClientModelValidationContext context)
        {
            MergeAttribute(context.Attributes, "data-val", "true");
            MergeAttribute(context.Attributes, "data-val-regex", GetErrorMessage(context));
            MergeAttribute(context.Attributes, "data-val-regex-pattern", pattern);
        }

        public override string GetErrorMessage(ModelValidationContextBase validationContext) =>
            GetErrorMessage(validationContext.ModelMetadata, validationContext.ModelMetadata.GetDisplayName());
    }
}
