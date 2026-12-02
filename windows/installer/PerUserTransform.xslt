<?xml version="1.0" encoding="UTF-8"?>
<xsl:stylesheet version="1.0"
                xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
                xmlns="http://schemas.microsoft.com/wix/2006/wi"
                xmlns:wix="http://schemas.microsoft.com/wix/2006/wi"
                exclude-result-prefixes="wix">
  <xsl:output method="xml" indent="yes" encoding="UTF-8" />

  <xsl:template match="@*|node()">
    <xsl:copy>
      <xsl:apply-templates select="@*|node()" />
    </xsl:copy>
  </xsl:template>

  <!-- Per-user installs require an HKCU RegistryValue KeyPath on every Component (ICE38) -->
  <xsl:template match="wix:Component">
    <xsl:copy>
      <xsl:apply-templates select="@*|node()" />
      <RegistryValue Root="HKCU" Key="Software\Ufuq\Files" Name="{@Id}" Type="integer" Value="1" KeyPath="yes" />
    </xsl:copy>
  </xsl:template>

  <xsl:template match="wix:File/@KeyPath" />
</xsl:stylesheet>
