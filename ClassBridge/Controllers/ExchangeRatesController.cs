using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// Today's rate from Egyptian pounds to one currency, for cb-money.js. Public:
// it is the same for everyone and says nothing about anyone.
[ApiController]
[AllowAnonymous]
[Route("api/exchange-rates")]
public sealed class ExchangeRatesController(ExchangeRates rates) : ControllerBase
{
    [HttpGet("{currency:length(3)}")]
    public IActionResult Get(string currency)
    {
        if (rates.Find(currency) is not { } found)
        {
            return NoContent();
        }

        Response.Headers.CacheControl = "public,max-age=3600";
        return Ok(new { rate = found.Rate, date = found.Date });
    }
}
