# W1 led the .NET 11 pilot. Combine with the active flag and cold throw.
$chosen=if($env:RAII_ROUTING_PILOT -eq '1'){'V5'}else{'W1'}

